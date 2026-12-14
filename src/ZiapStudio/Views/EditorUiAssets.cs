using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace ZiapStudio.Views;

internal static class EditorUiAssets
{
    public const string Host = "studio.ziap";
    public static void Map(CoreWebView2 core) => core.SetVirtualHostNameToFolderMapping(Host,
        Path.Combine(AppContext.BaseDirectory,"Assets"),CoreWebView2HostResourceAccessKind.Allow);
    public static bool IsAllowed(Uri uri)
    {
        if (uri.Scheme != "https" || uri.Host != Host) return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        return path is "/EditorUi/editor-ui.css" or "/EditorUi/editor-icons.js" or "/EditorUi/map-playtest.js" or "/EditorUi/map-playtest.css" or "/EditorUi/map-context.js" or "/EditorUi/map-context.css" or "/EditorUi/region-palette.js" or "/EditorUi/region-palette.css" or "/EditorUi/region-registry.html" or "/EditorUi/map-navigation.js" or "/EditorUi/map-navigation.css" or "/EditorUi/map-navigation-geometry.js" or "/MapRuntime/ZDP_FusionMaps.js" ||
            Regex.IsMatch(path,"^/Icons/Ionicons/[a-z0-9-]+\\.svg$");
    }
}
