namespace GraphEngine.CodeAsset;

public class CodeAssetDiagnostic
{
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public string? CodeNodeId { get; set; }
    public string? CodeFilePath { get; set; }
    public int? Line { get; set; }
}