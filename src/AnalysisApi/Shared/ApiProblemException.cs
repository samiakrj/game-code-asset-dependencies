namespace AnalysisApi.Shared;

/// <summary>A request the API rejects with a specific HTTP status and an explanation a GUI can show.</summary>
public sealed class ApiProblemException(int statusCode, string title, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
}
