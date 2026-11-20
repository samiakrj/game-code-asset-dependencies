namespace AnalysisApi.Shared;

/// <summary>Identifies a rejected request, its HTTP status, and the explanation for the client.</summary>
public sealed class ApiProblemException(int statusCode, string title, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
}
