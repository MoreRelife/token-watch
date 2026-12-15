using System;

namespace TokenWatch.Core;

public sealed record Rate(double Used, DateTimeOffset Reset, int Window);
public sealed record TokenEvent(DateTimeOffset At, long? Total, long? Last, Rate? Week, Rate? Short, string? PlanType = null);
public sealed record CodexSnapshot(Rate? Week, Rate? Short, double StartUsed, long Tokens, DateTimeOffset? Sample,
                                  int Files, int FilesRead, int Errors, CodexStatus Status = CodexStatus.Local, string? PlanType = null,
                                  int ResetCredits = 0, string? Detail = null, DateTimeOffset? BaselineAt = null)
{
    public static readonly CodexSnapshot Empty = new(null, null, 0, 0, null, 0, 0, 0, CodexStatus.Pending);
}
