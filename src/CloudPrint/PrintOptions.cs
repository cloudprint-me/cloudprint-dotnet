using System.Text.Json.Serialization;

namespace CloudPrint;

/// <summary>Print settings. Check the target printer's capabilities before overriding defaults.</summary>
public sealed record PrintOptions
{
    /// <summary>Number of copies, from 1 to 99.</summary>
    public int Copies { get; init; } = 1;
    /// <summary>Business purpose of the job.</summary>
    public PrintIntent Intent { get; init; } = PrintIntent.Document;
    /// <summary>Color preference.</summary>
    public ColorMode ColorMode { get; init; }
    /// <summary>Single-sided or double-sided printing.</summary>
    public DuplexMode DuplexMode { get; init; }
    /// <summary>Custom width in mm. Supply both dimensions (1–2000) together.</summary>
    public decimal? MediaWidthMm { get; init; }
    /// <summary>Custom height in mm.</summary>
    public decimal? MediaHeightMm { get; init; }
    /// <summary>Resolution from 72 to 2400 dots per inch.</summary>
    public int? Dpi { get; init; }
    /// <summary>Whether to fit the document to the available area.</summary>
    public ScaleMode ScaleMode { get; init; }
    /// <summary>Page orientation.</summary>
    public Orientation Orientation { get; init; }
    /// <summary>Horizontal offset in mm (−2000 to 2000).</summary>
    [JsonPropertyName("offset_x_mm")]
    public decimal OffsetXMm { get; init; }
    /// <summary>Vertical offset in mm (−2000 to 2000).</summary>
    [JsonPropertyName("offset_y_mm")]
    public decimal OffsetYMm { get; init; }
    /// <summary>Top margin in mm (0–2000).</summary>
    public decimal MarginTopMm { get; init; }
    /// <summary>Right margin in mm (0–2000).</summary>
    public decimal MarginRightMm { get; init; }
    /// <summary>Bottom margin in mm (0–2000).</summary>
    public decimal MarginBottomMm { get; init; }
    /// <summary>Left margin in mm (0–2000).</summary>
    public decimal MarginLeftMm { get; init; }

    internal void Validate()
    {
        if (Copies is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(Copies));
        if (Dpi is < 72 or > 2400)
            throw new ArgumentOutOfRangeException(nameof(Dpi));
        if (MediaWidthMm.HasValue != MediaHeightMm.HasValue ||
            MediaWidthMm is < 1 or > 2000 || MediaHeightMm is < 1 or > 2000)
            throw new ArgumentException("Supply both media dimensions between 1 and 2000 mm.");
        if (OffsetXMm is < -2000 or > 2000 || OffsetYMm is < -2000 or > 2000)
            throw new ArgumentException("Offsets must be between -2000 and 2000 mm.");
        if (MarginTopMm is < 0 or > 2000 || MarginRightMm is < 0 or > 2000 ||
            MarginBottomMm is < 0 or > 2000 || MarginLeftMm is < 0 or > 2000)
            throw new ArgumentException("Margins must be between 0 and 2000 mm.");
        if (!Enum.IsDefined(Intent) || !Enum.IsDefined(ColorMode) || !Enum.IsDefined(DuplexMode) ||
            !Enum.IsDefined(ScaleMode) || !Enum.IsDefined(Orientation))
            throw new ArgumentException("Unsupported print setting.");
    }
}
