using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

/// <summary>L'explorer del progetto: un selettore di sezione e l'albero della sezione scelta.</summary>
public sealed partial class ProjectExplorerView : UserControl
{
    private ObservableCollection<ProjectExplorerItemViewModel>? _roots;
    private string? _section;
    private bool _queued;
    // Un albero per sezione: ricambiare la sorgente di uno solo chiude l'app (corruzione di memoria nel TreeView),
    // e così ogni sezione ricorda le cartelle aperte.
    private readonly Dictionary<object, TreeView> _trees = new(ReferenceEqualityComparer.Instance);

    public ProjectExplorerView()
    {
        InitializeComponent();
        Loaded += (_, _) => { Listen(true); Rebuild(); };
        Unloaded += (_, _) => Listen(false);
    }

    public event Action<ProjectExplorerItemViewModel>? ItemInvoked;

    public ObservableCollection<ProjectExplorerItemViewModel>? Roots
    {
        get => _roots;
        set { Listen(false); _roots = value; Listen(true); Rebuild(); }
    }

    /// <summary>Vero quando le radici sono sezioni e non un semplice albero di file.</summary>
    private bool Sectioned => _roots is { Count: > 1 };

    private void Listen(bool on)
    {
        if (_roots is null) return;
        _roots.CollectionChanged -= RootsChanged;
        if (on) _roots.CollectionChanged += RootsChanged;
    }

    // Le radici arrivano una alla volta: si ridisegna una volta sola, a lista completa.
    private void RootsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_queued) return;
        _queued = DispatcherQueue.TryEnqueue(() => { _queued = false; Rebuild(); });
    }

    private void Rebuild()
    {
        var wanted = _section;
        Sections.Items.Clear();
        Trees.Children.Clear();
        _trees.Clear();
        Sections.Visibility = Sectioned ? Visibility.Visible : Visibility.Collapsed;
        if (_roots is null) return;
        if (!Sectioned) { Show(_roots, _roots); return; }
        foreach (var root in _roots) Sections.Items.Add(new SelectorBarItem { Text = root.Name, Tag = root });
        Sections.SelectedItem = Sections.Items.FirstOrDefault(i => i.Text == wanted) ?? Sections.Items[0];
        ShowSelected();
    }

    private void Sections_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => ShowSelected();

    private void ShowSelected()
    {
        if (Sections.SelectedItem is not { Tag: ProjectExplorerItemViewModel root }) return;
        _section = root.Name;
        Show(root, root.Children);
    }

    private TreeView Show(object key, object items)
    {
        if (!_trees.TryGetValue(key, out var tree))
        {
            tree = new TreeView { ItemTemplate = (DataTemplate)Resources["ItemTemplate"], SelectionMode = TreeViewSelectionMode.None };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tree, "Contenuto del progetto");
            tree.ItemInvoked += Tree_ItemInvoked;
            tree.ItemsSource = items;
            _trees[key] = tree;
            Trees.Children.Add(tree);
        }
        foreach (var other in _trees.Values) other.Visibility = ReferenceEquals(other, tree) ? Visibility.Visible : Visibility.Collapsed;
        return tree;
    }

    private void Tree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is ProjectExplorerItemViewModel item) ItemInvoked?.Invoke(item);
    }

    /// <summary>Mostra la voce in fondo alla catena, aprendo sezione e cartelle.</summary>
    public async Task<bool> RevealAsync(IReadOnlyList<ProjectExplorerItemViewModel> chain)
    {
        if (chain.Count == 0 || _roots is null) return false;
        TreeView tree;
        if (Sectioned)
        {
            if (Sections.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, chain[0])) is not { } section) return false;
            Sections.SelectedItem = section;
            tree = Show(chain[0], chain[0].Children);
            chain = chain.Skip(1).ToArray();
            if (chain.Count == 0) return false;
            await Task.Delay(60);
            tree.UpdateLayout();
        }
        else tree = Show(_roots, _roots);

        foreach (var parent in chain.Take(chain.Count - 1))
        {
            if (tree.ContainerFromItem(parent) is TreeViewItem container) container.IsExpanded = true;
            // I contenitori dei figli nascono al giro di layout successivo.
            await Task.Delay(60);
            tree.UpdateLayout();
        }

        if (tree.ContainerFromItem(chain[^1]) is not TreeViewItem target) return false;
        tree.SelectedItem = chain[^1];
        target.StartBringIntoView();
        return true;
    }
}
