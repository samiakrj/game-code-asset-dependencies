using System.Text.RegularExpressions;

namespace CodeGraphExtractor;

internal static partial class CodeAssetEdgeExtractor
{
    private static bool TryAddSceneOrBundleEdges(CodeAssetLoadReference reference, EdgeLinkState state)
    {
        var isSceneLoad = reference.Api.StartsWith("SceneManager.", StringComparison.Ordinal);
        if (!isSceneLoad && !reference.Api.StartsWith("AssetBundle.", StringComparison.Ordinal)) return false;
        if (reference.FieldLookup is not { } field)
        {
            if (isSceneLoad) AddSceneLoadEdges(reference, null, state);
            else AddBundleLoadEdges(reference, null, state);
            return true;
        }
        var values = state.SerializedValues.GetValueOrDefault((field.CodeNodeId, field.PropertyPath)) ?? [];
        if (values.Length == 0)
        {
            if (isSceneLoad) AddSceneLoadEdges(reference with { FieldLookup = null, IsPotential = true }, null, state);
            else AddBundleLoadEdges(reference with { FieldLookup = null, IsPotential = true }, null, state);
        }
        foreach (var value in values)
        {
            var configured = reference with { LookupKey = value.Value, FieldLookup = null };
            if (isSceneLoad) AddSceneLoadEdges(configured, value, state);
            else AddBundleLoadEdges(configured, value, state);
        }
        return true;
    }

    private static void AddSceneLoadEdges(CodeAssetLoadReference reference, UnitySerializedValue? configured, EdgeLinkState state)
    {
        AssetIdentity[] candidates;
        if (reference.UsesSceneBuildIndex)
        {
            var index = reference.SceneBuildIndex;
            if (index is null && int.TryParse(reference.LookupKey, out var configuredIndex)) index = configuredIndex;
            candidates = state.BuildScenes.Where(scene => index is null || scene.BuildIndex == index)
                .Where(scene => state.AssetsByGuid.ContainsKey(scene.AssetGuid)).Select(scene => state.AssetsByGuid[scene.AssetGuid]).ToArray();
            if (index is null) reference = reference with { IsPotential = true };
        }
        else
        {
            var buildMatches = state.BuildScenes.OrderBy(scene => scene.BuildIndex).Where(scene => MatchesSceneKey(scene.Path, reference)).ToArray();
            if (reference.LookupKey is not null && buildMatches.Length > 0) buildMatches = [buildMatches[0]];
            var scenes = buildMatches.Select(scene => scene.AssetGuid).ToList();
            if (scenes.Count == 0 || reference.LookupKey is null)
            {
                scenes.AddRange(state.AssetBundles.Where(entry => entry.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                    && MatchesSceneKey(entry.Path, reference)).Select(entry => entry.AssetGuid));
                if (scenes.Count > 0) reference = reference with { IsPotential = true };
            }
            candidates = scenes.Distinct(StringComparer.OrdinalIgnoreCase).Where(state.AssetsByGuid.ContainsKey).Select(guid => state.AssetsByGuid[guid]).ToArray();
            if (reference.LookupKey is null) reference = reference with { IsPotential = true };
        }
        if (candidates.Length == 0)
        {
            AddLoadDiagnostic("UnresolvedSceneLoad", "The scene does not match an enabled Build Settings scene or known bundled scene.", reference, state);
            return;
        }
        AddCandidateAssetEdges(reference, configured, candidates,
            isEditorLoad: false, isFolderLoad: false, isAddressableLoad: false, state);
        if (reference.IsPotential) AddLoadDiagnostic("PotentialSceneLoad", "The scene selection has multiple static possibilities or depends on a loaded bundle.", reference, state);
    }

    private static bool MatchesSceneKey(string path, CodeAssetLoadReference reference)
    {
        var keys = new[] { path, Path.ChangeExtension(path, null), Path.GetFileNameWithoutExtension(path) };
        return reference.LookupKey is { } key ? keys.Contains(key, StringComparer.OrdinalIgnoreCase)
            : reference.KeyPattern is null || keys.Any(candidate => MatchesKeyPattern(candidate, reference.KeyPattern));
    }

    private static void AddBundleLoadEdges(CodeAssetLoadReference reference, UnitySerializedValue? configured, EdgeLinkState state)
    {
        if (reference.HasDynamicTypeFilter)
            AddLoadDiagnostic("DynamicTypeFilter", "The requested bundle type cannot be resolved; all matching asset types remain candidates.", reference, state);
        if (reference.Api is "AssetBundle.LoadFromFile" or "AssetBundle.LoadFromFileAsync")
        {
            var projectPath = reference.LookupKey?.Replace('\\', '/');
            if (projectPath is not null && !projectPath.StartsWith("Assets/", StringComparison.Ordinal)
                && !projectPath.StartsWith("Packages/", StringComparison.Ordinal)) projectPath = null;
            var files = projectPath is null ? [] : state.AssetsByPath.GetValueOrDefault(projectPath) ?? [];
            if (files.Length > 0) AddCandidateAssetEdges(reference, configured, files,
                isEditorLoad: false, isFolderLoad: false, isAddressableLoad: false, state);
            return;
        }
        var entries = state.AssetBundles.Where(entry => reference.BundleName is null || BundleNamesMatch(entry.BundleName, reference.BundleName))
            .Where(entry => !entry.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToArray();
        var loadsAll = reference.Api is "AssetBundle.LoadAllAssets" or "AssetBundle.LoadAllAssetsAsync";
        var matches = entries.Where(entry => loadsAll || MatchesBundleAssetKey(entry.Path, reference))
            .Where(entry => reference.RequestedType is null || entry.LoadableTypes?.Contains(reference.RequestedType, StringComparer.Ordinal) == true).ToArray();
        var candidates = matches.Where(entry => state.AssetsByGuid.ContainsKey(entry.AssetGuid)).Select(entry => state.AssetsByGuid[entry.AssetGuid]).Distinct().ToArray();
        if (entries.Length == 0 && reference.LookupKey is not null)
            candidates = state.AssetsByGuid.Values.Where(asset => !asset.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                    && MatchesBundleAssetKey(asset.Path, reference) && (reference.RequestedType is null
                        || state.LoadableTypesByGuid.GetValueOrDefault(asset.Guid, []).Contains(reference.RequestedType, StringComparer.Ordinal))).ToArray();
        if (candidates.Length == 0)
        {
            AddLoadDiagnostic("UnresolvedAssetBundleLoad", "The load matches no known bundle member or project asset of the requested type.", reference, state);
            return;
        }
        // Importer assignments describe intended contents; externally built or replaced bundle bytes can differ.
        AddCandidateAssetEdges(reference with { IsPotential = true }, configured, candidates,
            isEditorLoad: false, isFolderLoad: loadsAll, isAddressableLoad: false, state);
        AddLoadDiagnostic("PotentialAssetBundleLoad", "Static candidates use saved bundle assignments and asset names; bundle bytes were not executed or loaded.", reference, state);
    }

    private static bool MatchesBundleAssetKey(string assetPath, CodeAssetLoadReference reference)
    {
        var keys = new[] { assetPath, Path.GetFileName(assetPath), Path.GetFileNameWithoutExtension(assetPath) };
        return reference.LookupKey is { } key ? keys.Contains(key, StringComparer.OrdinalIgnoreCase)
            : reference.KeyPattern is null || keys.Any(candidate => MatchesKeyPattern(candidate, reference.KeyPattern));
    }

    private static bool BundleNamesMatch(string configured, string requested) => configured.Equals(requested, StringComparison.OrdinalIgnoreCase)
        || configured.EndsWith("/" + requested, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesKeyPattern(string value, string pattern)
    {
        try { return Regex.IsMatch(value, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking); }
        catch (NotSupportedException) { return true; }
    }
}
