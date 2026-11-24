namespace CodeGraphExtractor;

/// <summary>
/// Identifies the saved inputs of a Unity project from file paths, sizes, and write times. It does not read file contents.
/// <see cref="Structure"/> covers every input file and the names of C# files. <see cref="Code"/> covers C# file contents.
/// </summary>
/// <remarks>
/// A change only to <see cref="Code"/> means that existing C# files were edited. The compilation manifest and saved
/// Unity data stay valid, so Roslyn can run without Unity.
/// </remarks>
public sealed partial record ProjectFingerprint(string Structure, string Code);
