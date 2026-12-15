using System;

namespace TokenWatch.Core;

public record UsageDay(DateOnly Date, long Tokens);
public record WeightSuggestion(double[] Weights, int SampleDays);
