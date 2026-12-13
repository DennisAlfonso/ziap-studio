using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZiapStudio.Platform;

/// <summary>Operazioni di Windows sui file del progetto: Cestino, Esplora file, apertura sicura.</summary>
internal static class ProjectFileShell
{
    private static readonly HashSet<string> OpenWithDefaultApp = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".ogg", ".m4a", ".wav", ".mp3", ".webm", ".mp4", ".txt", ".md", ".csv",
    };

    private static readonly HashSet<string> OpenWithNotepad = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".js", ".mjs", ".cjs", ".ts", ".css", ".html", ".xml", ".yml", ".yaml", ".ini", ".cfg", ".log",
        ".gitignore", ".gitattributes", ".rmmzproject", ".efkproj", ".bat", ".cmd", ".ps1", ".vbs",
    };

    /// <summary>
    /// Apre un file senza mai eseguirlo: con l'associazione di Windows un .js partirebbe come script.
    /// I formati sconosciuti vengono solo mostrati in Esplora file.
    /// </summary>
    public static void Open(string fullPath)
    {
        var extension = Path.GetExtension(fullPath);
        if (OpenWithDefaultApp.Contains(extension))
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        else if (OpenWithNotepad.Contains(extension))
        {
            var start = new ProcessStartInfo("notepad.exe");
            start.ArgumentList.Add(fullPath);
            Process.Start(start);
        }
        else
        {
            Reveal(fullPath);
        }
    }

    /// <summary>Mostra il file in Esplora file; se non esiste più, apre la cartella più vicina.</summary>
    public static void Reveal(string fullPath)
    {
        var path = Path.GetFullPath(fullPath);
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
            return;
        }

        var folder = Path.GetDirectoryName(path);
        while (folder is not null && !Directory.Exists(folder)) folder = Path.GetDirectoryName(folder);
        if (folder is not null) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\""));
    }

    public static void MoveToRecycleBin(string fullPath)
    {
        var operation = new FileOperation
        {
            Function = 3, // FO_DELETE
            From = Path.GetFullPath(fullPath) + "\0\0",
            // ALLOWUNDO, NOCONFIRMATION, SILENT, NOERRORUI; WANTNUKEWARNING avvisa se il Cestino non è disponibile.
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x4000,
        };
        var result = SHFileOperation(ref operation);
        if (result != 0 || File.Exists(operation.From.TrimEnd('\0')))
            throw new IOException($"Impossibile spostare nel Cestino {Path.GetFileName(fullPath)}.",
                result == 0 ? null : new Win32Exception(result));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileOperation operation);
}
