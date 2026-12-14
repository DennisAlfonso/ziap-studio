using System.Text.Json;
using ZiapStudio.Services.Updates;

try
{
    var manifestPath = args[1];
    var bytes = File.ReadAllBytes(manifestPath);
    var manifest = JsonSerializer.Deserialize(bytes, StudioUpdateJsonContext.Default.StudioBuildManifest)!;
    var signature = JsonSerializer.Deserialize(File.ReadAllBytes(manifestPath + ".sig"), StudioUpdateJsonContext.Default.StudioManifestSignature)!;
    var signed = new StudioSignedManifest(Convert.ToBase64String(bytes), signature);
    var package = Path.Combine(Path.GetDirectoryName(manifestPath)!, "releases", manifest.Build.ToString(), "win-x64", manifest.Packages.Single(p => p.Rid == "win-x64").FileName);
    using var lease = StudioUpdateFiles.OpenApplicationLease(Path.GetDirectoryName(args[0])!);
    using var prepared = await StudioUpdateHost.PrepareAsync(args[0], package, "win-x64", manifest, signed, default);
    File.WriteAllText(args[2], prepared.Job.Id);
    prepared.CommitShutdown();
}
catch (Exception error)
{
    File.WriteAllText(args[2] + ".error", error.ToString());
    Environment.ExitCode = 1;
}
