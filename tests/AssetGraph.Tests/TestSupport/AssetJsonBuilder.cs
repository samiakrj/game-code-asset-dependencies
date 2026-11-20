namespace GraphEngine.Tests.TestSupport;

using GraphEngine.Asset;

/// <summary>
/// Creates Unity asset-scan JSON for <c>AssetGraphEngine.Build</c>.
/// </summary>
/// <remarks>
/// Unity serializes asset field names with leading underscores.
/// This helper uses the same field names.
/// </remarks>
internal static class AssetJsonBuilder
{
    /// <summary>An empty asset scan.</summary>
    internal const string EmptyScan = """{ "items": [] }""";

    /// <summary>
    /// Builds a scan payload from asset descriptors of the form
    /// <c>(guid, name, path, type, dependencyGuids)</c>.
    /// </summary>
    /// <remarks>
    /// A missing target GUID creates a dangling edge for the validation tests.
    /// </remarks>
    internal static string Build(
        params (string guid, string name, string path, string type, string[] deps)[] assets)
    {
        var items = string.Join(",", assets.Select(a =>
        {
            var deps = string.Join(",", a.deps.Select(d => $"\"{d}\""));
            return $$$"""
                {
                    "_guid": "{{{a.guid}}}",
                    "_name": "{{{a.name}}}",
                    "_path": "{{{a.path}}}",
                    "_type": "{{{a.type}}}",
                    "_dependencies": [{{{deps}}}]
                }
                """;
        }));
        return $$$"""{ "items": [{{{items}}}] }""";
    }

    /// <summary>
    /// Creates a scan with one isolated asset.
    /// </summary>
    internal static string SingleAsset(string guid = "guid-a", string name = "A") =>
        Build((guid, name, $"Assets/{name}", "Texture", []));
}