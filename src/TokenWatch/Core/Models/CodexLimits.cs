namespace TokenWatch.Core;

public sealed record CodexLimits(Rate Week, Rate? Short, string? PlanType, int ResetCredits, string AccountKey);
public sealed record CodexReadResult(CodexLimits? Data, string? Error = null, UsageDay[]? Usage = null);
