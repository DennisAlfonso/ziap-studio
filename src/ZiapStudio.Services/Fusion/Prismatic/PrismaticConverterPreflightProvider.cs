using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Prismatic;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Preflight;
using ZiapStudio.Services.Integrations;

namespace ZiapStudio.Services.Fusion.Prismatic;

public sealed class PrismaticConverterPreflightProvider(FileSystemService fileSystem, PrismaticConverterService service) : IPreflightProvider
{
    public string Scope => "PrismaticConverter";
    public async Task<IReadOnlyList<PreflightIssue>> ScanAsync(ZiapProject project, CancellationToken cancellationToken = default)
    {
        var integration = new PrismaticConverterIntegrationProvider(fileSystem);
        if (!await integration.IsAvailableAsync(project, cancellationToken)) return [];
        try
        {
            var descriptor = (await integration.GetDocumentsAsync(project, cancellationToken))[0];
            var document = await service.LoadAsync(project, descriptor, cancellationToken);
            return PrismaticConverterValidator.Validate(document.Catalog, document).Select(d => Issue(d.Path, d.Message, d.IsError)).ToArray();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        { return [Issue("catalog", "Catalogo non leggibile: " + e.Message, true)]; }
    }
    private PreflightIssue Issue(string path, string message, bool error)
    {
        uint hash = 2166136261; foreach (var c in path) hash = unchecked((hash ^ c) * 16777619);
        return new PreflightIssue { Scope = Scope, RuleId = "prismatic." + path, RecordId = (int)(hash & 0x7fffffff), RecordName = "Convertitore Prismatico",
            Severity = error ? PreflightSeverity.Error : PreflightSeverity.Warning, Message = message, Details = path, NavigationTarget = new Uri(PrismaticConverterIntegrationProvider.ResourceUri) };
    }
}
