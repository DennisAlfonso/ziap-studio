using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Drops;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Preflight;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Fusion.Drops;

public sealed class DropTablesPreflightProvider(FileSystemService fs, DropTablesService service) : IPreflightProvider
{
    public string Scope => "DropTables";
    public async Task<IReadOnlyList<PreflightIssue>> ScanAsync(ZiapProject project, CancellationToken cancellationToken = default)
    {
        var provider = new DropTablesIntegrationProvider(fs); if (!await provider.IsAvailableAsync(project, cancellationToken)) return [];
        try
        {
            var document = await service.LoadAsync(project, (await provider.GetDocumentsAsync(project, cancellationToken))[0], cancellationToken);
            var diagnostics = DropTablesCatalog.Analyze(document.Catalog, document.Items).Diagnostics.ToList();
            if (!document.PluginActive) diagnostics.Add(new("plugins", "Il runtime FHD_DropTables / CGMZ_DropTables non è attivo.", false));
            return diagnostics.Select(d => {
                uint id = 2166136261; foreach (var c in d.Path) id = unchecked((id ^ c) * 16777619);
                return new PreflightIssue { Scope = Scope, RuleId = "drops." + d.Path, RecordId = (int)(id & 0x7fffffff), RecordName = "Sintocasse e premi", Severity = d.IsError ? PreflightSeverity.Error : PreflightSeverity.Warning,
                    Message = d.Message, Details = d.Path, NavigationTarget = new Uri(DropTablesIntegrationProvider.ResourceUri + (d.TableId is not null ? "table/" + Uri.EscapeDataString(d.TableId) : "")) };
            }).ToArray();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        { return [new PreflightIssue { Scope = Scope, RuleId = "drops.catalog.invalid", RecordId = 0, RecordName = "Sintocasse e premi", Severity = PreflightSeverity.Error, Message = e.Message, NavigationTarget = new Uri(DropTablesIntegrationProvider.ResourceUri) }]; }
    }
}
