namespace TokenWatch.Core;

public sealed record AgyReadResult(GeminiQuotaState? Data, string? Error = null);
