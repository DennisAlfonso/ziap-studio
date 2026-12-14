using System.Text.Json;
using ZiapStudio.Services.Updates;

var root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
try
{
    using var lease = StudioUpdateFiles.OpenApplicationLease(root);
    if (args.Contains("--recover-start"))
    {
        if (!StudioUpdateStartup.StartRecoveryIfNeeded(root)) throw new Exception("Recovery was not detected");
        return;
    }
    if (args.Contains("--ziap-update-result"))
    {
        File.WriteAllText(Path.Combine(root, "result-restored.txt"), File.ReadAllText(Path.Combine(root, "payload.txt")));
        return;
    }
    if (args.Contains("--ziap-update-job"))
    {
        if (File.ReadAllText(Path.Combine(root, "payload.txt")) == "wait")
        {
            File.WriteAllText(Path.Combine(root, "result-child-pid.txt"), Environment.ProcessId.ToString());
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
        if (File.ReadAllText(Path.Combine(root, "payload.txt")) == "broken") Environment.Exit(17);
        var startup = StudioUpdateStartup.Read(args, root, "1.2.3", 12) ?? throw new Exception("Missing startup handshake");
        await startup.ConfirmAsync();
        File.WriteAllText(Path.Combine(root, "result-success.txt"), File.ReadAllText(Path.Combine(root, "payload.txt")));
        return;
    }
    var signed = JsonSerializer.Deserialize(File.ReadAllBytes(args[2]), StudioUpdateJsonContext.Default.StudioSignedManifest)!;
    var manifest = StudioReleaseTrust.Default.Verify(signed);
    using var prepared = await StudioUpdateHost.PrepareAsync(Path.Combine(root, "ZiapStudio.exe"), args[1], "win-x64", manifest, signed, default);
    File.WriteAllText(Path.Combine(root, "result-ready.txt"), prepared.Job.Id);
    if (args[0] == "cancel")
    {
        prepared.Dispose();
        File.WriteAllText(Path.Combine(root, "result-cancelled.txt"), File.ReadAllText(Path.Combine(root, "payload.txt")));
        await Task.Delay(500);
        return;
    }
    prepared.CommitShutdown();
}
catch (Exception error)
{
    File.WriteAllText(Path.Combine(root, "result-error.txt"), error.ToString());
    Environment.ExitCode = 1;
}
