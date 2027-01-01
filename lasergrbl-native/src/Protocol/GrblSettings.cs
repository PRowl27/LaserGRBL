using System.Collections.Immutable;

namespace Protocol;

/// <summary>GRBL's $n=value settings. A value that was not read is null, which is not the same as GRBL's default.</summary>
public sealed record GrblSettings
{
    public static readonly GrblSettings Empty = new();

    /// <summary>The values as GRBL printed them, by number.</summary>
    public ImmutableSortedDictionary<int, string> Values { get; private init; } = ImmutableSortedDictionary<int, string>.Empty;

    public GrblSettings With(int number, string value) => new() { Values = Values.SetItem(number, value) };

    public bool? ReportsInches => Flag(13);
    public bool? SoftLimits => Flag(20);
    public bool? HomingEnabled => Flag(22);
    public decimal? MaxPower => Number(30);
    public decimal? MinPower => Number(31);
    public bool? LaserMode => Flag(32);
    public decimal? MaxRateX => Number(110);
    public decimal? MaxRateY => Number(111);
    public decimal? AccelerationX => Number(120);
    public decimal? AccelerationY => Number(121);
    public decimal? TravelX => Number(130);
    public decimal? TravelY => Number(131);

    private decimal? Number(int number)
    { return Values.TryGetValue(number, out string? text) && GrblResponseParser.Number(text, out decimal value) ? value : null; }

    private bool? Flag(int number) => Number(number) is { } value ? value != 0 : null;
}
