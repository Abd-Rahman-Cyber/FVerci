namespace Verci.Models;

public sealed class AppSettings
{
    // ── Visual style ──────────────────────────────────────────────
    public VisualStyle VisualStyle { get; set; } = VisualStyle.FisheyeVisual;
    public List<VisualStyle> PinnedStyles { get; set; } =
    [
        VisualStyle.Codestyle,
        VisualStyle.Branches,
        VisualStyle.Constellation
    ];

    // ── Aesthetics ────────────────────────────────────────────────
    public bool MatchAlbumCover { get; set; } = true;
    public string LyricColor { get; set; } = "#FFFFFF";
    public string HighlightColor { get; set; } = "#FF5F57";
    public string SecondaryColor { get; set; } = "#8E8E98";
    public string BackgroundColor { get; set; } = "#00000000";

    // ── Typography (7 Verci typefaces) ────────────────────────────
    public LyricTypeface Typeface { get; set; } = LyricTypeface.SfPro;
    public double FontSize { get; set; } = 28.0;

    // ── Display & Overlay ─────────────────────────────────────────
    public List<string> EnabledDisplayIds { get; set; } = [];
    public bool OverlayEnabled { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool KeepScreenAwake { get; set; } = false;
    public bool ShowWhenUnlockedOnly { get; set; } = true;
    public double OverlayOpacity { get; set; } = 0.95;
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.BottomCenter;

    // ── Tray & Window ─────────────────────────────────────────────
    public bool ShowInTray { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public double WindowWidth { get; set; } = 1500;
    public double WindowHeight { get; set; } = 940;
}

public enum VisualStyle
{
    Codestyle,
    CodestyleVisual,
    Branches,
    // Value 3 belonged to the removed Web style.
    Constellation = 4,
    AppleDesign,
    // New recreation styles are appended to preserve existing saved numeric values.
    NativeDesign,
    Ship,
    KineticType,
    Fisheye,
    Visual,
    FisheyeVisual,
    // Values 12 and 14 belonged to removed styles. Preserve later saved values.
    NativeDesignMap = 13,
    Random = 15
}

public enum LyricTypeface
{
    Grotesque,
    Geometric,
    Futura,
    Rounded,
    Serif,
    Didone,
    Monospace,
    // Explicit original-app font names are appended so persisted legacy numeric values
    // retain their existing meaning.
    SegoeUiVariable,
    Nunito,
    Georgia,
    Arial,
    Mulish,
    Jost,
    BodoniModa,
    // Reference font labels, backed by close Windows system font equivalents.
    SfPro,
    SfRounded,
    NewYork,
    HelveticaNeue,
    AvenirNext,
    Didot
}

public enum OverlayPosition
{
    TopLeft, TopCenter, TopRight,
    MiddleLeft, MiddleCenter, MiddleRight,
    BottomLeft, BottomCenter, BottomRight
}
