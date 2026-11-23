namespace CodeGraphExtractor;

/// <summary>Reports the duration of one analysis stage, such as the Unity export or the Roslyn code graph.</summary>
public sealed record StageTiming(string Stage, double Seconds);
