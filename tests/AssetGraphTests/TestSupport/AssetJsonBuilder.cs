namespace GraphEngine.Tests.TestSupport;

using GraphEngine.Asset;

/// <summary>
/// Builds the JSON payload written by the Unity editor exporter
/// (see <c>unity/com.gamedev.asset-dependency-visualizer</c>) and consumed by
/// <c>GraphEngine.Build</c>.
/// </summary>
/// <remarks>
/// The leading underscores on the property names are part of the wire format,
/// not a mistake - Unity's serializer emits them. Keeping them here means this
/// helper doubles as executable documentation of the contract between the
/// Unity plugin and the engine.
/// </remarks>
internal static class AssetJsonBuilder
{
    /// <summary>A scan that found no assets at all.</summary>
    internal const string EmptyScan = """{ "items": [] }""";

    /// <summary>
    /// Builds a scan payload from asset descriptors of the form
    /// <c>(guid, name, path, type, dependencyGuids)</c>.
    /// </summary>
    /// <remarks>
    /// A dependency GUID that is not itself declared as an asset produces a
    /// dangling edge, which is exactly what the validation tests rely on.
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
    /// Builds a scan containing a single asset with no dependencies.
    /// </summary>
    internal static string SingleAsset(string guid = "guid-a", string name = "A") =>
        Build((guid, name, $"Assets/{name}", "Texture", []));
}