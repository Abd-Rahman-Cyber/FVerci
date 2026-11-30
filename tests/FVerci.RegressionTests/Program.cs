using Verci.Models;
using Verci.Renderers;
using Verci.Services;
using SkiaSharp;
using Verci.Core;

int assertions = 0;

void Check(bool condition, string description)
{
    assertions++;
    if (!condition) throw new InvalidOperationException($"Assertion failed: {description}");
}

void Equal<T>(T expected, T actual, string description)
    where T : notnull
    => Check(EqualityComparer<T>.Default.Equals(expected, actual),
        $"{description}; expected '{expected}', got '{actual}'");

ulong BitmapSignature(SKBitmap bitmap)
{
    const ulong offset = 14695981039346656037UL;
    const ulong prime = 1099511628211UL;
    ulong hash = offset;
    for (int y = 0; y < bitmap.Height; y += 2)
    for (int x = 0; x < bitmap.Width; x += 2)
    {
        var color = bitmap.GetPixel(x, y);
        hash = (hash ^ color.Alpha) * prime;
        hash = (hash ^ color.Red) * prime;
        hash = (hash ^ color.Green) * prime;
        hash = (hash ^ color.Blue) * prime;
    }
    return hash;
}

RenderContext MakeRenderContext(IReadOnlyList<LyricLine> lines, TimeSpan position, double elapsedSeconds = 1.7)
    => new()
    {
        Lines = lines,
        Position = position,
        Width = 960,
        Height = 540,
        LyricColor = SKColors.White,
        HighlightColor = SKColor.Parse("#FF5F57"),
        SecondaryColor = SKColor.Parse("#8E8E98"),
        Typeface = LyricTypeface.SfPro,
        FontSize = 32,
        OverlayPosition = OverlayPosition.MiddleCenter,
        ElapsedSeconds = elapsedSeconds,
        IsPreview = true
    };

ulong RenderSignature(ILyricRenderer renderer, RenderContext context)
{
    using var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, context);
    canvas.Flush();
    return BitmapSignature(bitmap);
}

RenderContext ResizeRenderContext(RenderContext source, float width, float height)
    => new()
    {
        Lines = source.Lines,
        Position = source.Position,
        Width = width,
        Height = height,
        LyricColor = source.LyricColor,
        HighlightColor = source.HighlightColor,
        SecondaryColor = source.SecondaryColor,
        Typeface = source.Typeface,
        FontSize = source.FontSize,
        OverlayPosition = source.OverlayPosition,
        ElapsedSeconds = source.ElapsedSeconds,
        IsPreview = source.IsPreview
    };

bool RenderHasInk(ILyricRenderer renderer, RenderContext context, int width, int height,
    SKRect? region = null)
{
    using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, ResizeRenderContext(context, width, height));
    canvas.Flush();
    SKRect area = region ?? new SKRect(0f, 0f, width, height);
    int left = Math.Clamp((int)area.Left, 0, width - 1);
    int top = Math.Clamp((int)area.Top, 0, height - 1);
    int right = Math.Clamp((int)Math.Ceiling(area.Right), left + 1, width);
    int bottom = Math.Clamp((int)Math.Ceiling(area.Bottom), top + 1, height);
    for (int y = top; y < bottom; y += 2)
    for (int x = left; x < right; x += 2)
        if (bitmap.GetPixel(x, y).Alpha > 0) return true;
    return false;
}

bool RenderHasMapPin(ILyricRenderer renderer, RenderContext context, int width, int height,
    SKRect region)
{
    using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, ResizeRenderContext(context, width, height));
    canvas.Flush();
    int left = Math.Clamp((int)region.Left, 0, width - 1);
    int top = Math.Clamp((int)region.Top, 0, height - 1);
    int right = Math.Clamp((int)Math.Ceiling(region.Right), left + 1, width);
    int bottom = Math.Clamp((int)Math.Ceiling(region.Bottom), top + 1, height);
    for (int y = top; y < bottom; y++)
    for (int x = left; x < right; x++)
    {
        var color = bitmap.GetPixel(x, y);
        if (color.Alpha > 48 && color.Red > 100 && color.Red > color.Green * 1.45f
            && color.Red > color.Blue * 1.2f)
            return true;
    }
    return false;
}

SKRect GetInkBounds(ILyricRenderer renderer, RenderContext context, int width, int height)
{
    using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, ResizeRenderContext(context, width, height));
    canvas.Flush();
    int left = width, top = height, right = -1, bottom = -1;
    for (int y = 0; y < height; y += 2)
    for (int x = 0; x < width; x += 2)
    {
        if (bitmap.GetPixel(x, y).Alpha == 0) continue;
        left = Math.Min(left, x); top = Math.Min(top, y);
        right = Math.Max(right, x); bottom = Math.Max(bottom, y);
    }
    return right < left ? SKRect.Empty : new SKRect(left, top, right + 1, bottom + 1);
}

void WriteRenderAuditImage(string directory, string name, ILyricRenderer renderer,
    IReadOnlyList<LyricLine> lines, TimeSpan position)
{
    using var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Black);
    renderer.Render(canvas, MakeRenderContext(lines, position, position.TotalSeconds));
    canvas.Flush();
    using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(Path.Combine(directory, $"{name}.png"), encoded.ToArray());
}

void WriteRenderAuditSequence(string directory, string name, ILyricRenderer renderer,
    IReadOnlyList<LyricLine> lines, double durationSeconds = 8.0, int framesPerSecond = 30)
{
    string outputDirectory = Path.Combine(directory, name);
    Directory.CreateDirectory(outputDirectory);
    int frameCount = (int)Math.Ceiling(durationSeconds * framesPerSecond);
    for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
    {
        double seconds = frameIndex / (double)framesPerSecond;
        var position = TimeSpan.FromSeconds(seconds);
        using var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        renderer.Render(canvas, MakeRenderContext(lines, position, seconds));
        canvas.Flush();
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(outputDirectory, $"frame_{frameIndex:D4}.png"), encoded.ToArray());
    }
}

var duration = TimeSpan.FromSeconds(10);
var freshSettings = new AppSettings();
Equal(VisualStyle.FisheyeVisual, freshSettings.VisualStyle,
    "first-run gallery selection matches the recorded Fisheye Visual selection");
Equal(LyricTypeface.SfPro, freshSettings.Typeface,
    "first-run typeface matches the recorded SF Pro selection");
Equal(0, LyricsService.ParseLrc("", duration).Count, "empty lyrics produce no lines");
Check(LyricsService.ContainsTimedLyrics("[offset:0]\n[00:00.00]First lyric"),
    "timed lyrics are detected after metadata tags");
Check(!LyricsService.ContainsTimedLyrics("[ti:Instrumental]\n[ar:Example]"),
    "metadata-only lyrics are not treated as timed lyrics");

var repeated = LyricsService.ParseLrc("""
    [ar:Example Artist]
    [ti:Repeated chorus]
    plain un-timed metadata
    [00:02.40][00:01.2]Repeat this line
    [00:05.00]Next line
    """, duration);
Equal(3, repeated.Count, "metadata is ignored and repeated timestamps create separate lines");
Equal(TimeSpan.FromMilliseconds(1200), repeated[0].StartTime, "two-digit order is sorted and tenths are parsed");
Equal(TimeSpan.FromMilliseconds(2400), repeated[1].StartTime, "second repeated timestamp is parsed");
Equal("Repeat this line", repeated[0].Text, "all timestamp tags are removed from repeated lyric text");
Equal(TimeSpan.FromMilliseconds(2400), repeated[0].EndTime, "repeated lines end at the next timestamp");
Equal(TimeSpan.FromSeconds(10), repeated[^1].EndTime, "last line ends at track duration");

var enhanced = LyricsService.ParseLrc("""
    [00:01.00]<00:01.05>Words <00:01.55>are <00:02.00>timed
    [00:03.00]Next
    """, duration);
Equal(3, enhanced[0].Words.Count, "enhanced word timing splits each tagged word");
Equal("Words", enhanced[0].Words[0].Text, "first enhanced word text is clean");
Equal(TimeSpan.FromMilliseconds(1050), enhanced[0].Words[0].StartTime, "first enhanced timestamp is parsed");
Equal(TimeSpan.FromMilliseconds(1550), enhanced[0].Words[0].EndTime, "enhanced word ends at the next word timestamp");
Equal(TimeSpan.FromSeconds(3), enhanced[0].Words[^1].EndTime, "last enhanced word ends at the next lyric line");
Check(enhanced[0].HasWordTiming, "Enhanced LRC records exact word-timing mode");
Check(enhanced[0].Words.All(word => word.HasExplicitTiming),
    "Enhanced LRC marks every parsed word as explicitly timed");
Equal(0.5f, RendererHelpers.WordProgress(enhanced[0].Words[0], TimeSpan.FromMilliseconds(1300)),
    "Enhanced LRC interpolates between the source word timestamps");
Equal(0, RendererHelpers.FindFocalWordIndex(enhanced[0], TimeSpan.FromMilliseconds(1300)),
    "Enhanced LRC keeps the first word in focus until the next source timestamp");
Equal(1, RendererHelpers.FindFocalWordIndex(enhanced[0], TimeSpan.FromMilliseconds(1700)),
    "Enhanced LRC advances focus at the next source timestamp");

var plain = LyricsService.ParseLrc("[00:01.25]A longer lyric line", TimeSpan.FromSeconds(8));
Check(plain[0].Words.Count > 1, "plain LRC words remain individually renderable");
Check(!plain[0].HasWordTiming, "plain LRC is marked line-synchronized");
Check(plain[0].Words.All(word => word.StartTime == plain[0].StartTime && word.EndTime == plain[0].EndTime),
    "plain LRC words share the source line timing");
Check(plain[0].Words.All(word => !word.HasExplicitTiming),
    "plain LRC does not claim word-level timestamps");
Equal(0f, RendererHelpers.WordProgress(plain[0].Words[0], plain[0].StartTime - TimeSpan.FromMilliseconds(1)),
    "plain LRC words remain inactive before the line timestamp");
Equal(1f, RendererHelpers.WordProgress(plain[0].Words[0], plain[0].StartTime),
    "plain LRC activates the complete line at its source timestamp");
Equal(plain[0].Words.Count / 2, RendererHelpers.FindFocalWordIndex(plain[0], plain[0].StartTime),
    "plain LRC uses a centered visual focus without inventing word timing");
Equal(0f, RendererHelpers.RendererWordProgress(plain[0], 2, plain[0].StartTime - TimeSpan.FromMilliseconds(1)),
    "non-Native renderers keep a plain-LRC word hidden only before its line starts");
Equal(1f, RendererHelpers.RendererWordProgress(plain[0], plain[0].Words.Count - 1, plain[0].StartTime),
    "non-Native renderers show the full plain-LRC line when its source timestamp arrives");

var preview = LyricsService.GetPreviewTrack().Lines;
Equal("Streetlights hum when you walk in", string.Join(" ", preview[0].Words.Select(word => word.Text)),
    "the opening preview lyric matches the Verci reference recording");
Equal("Every clock in the city slows down", string.Join(" ", preview[1].Words.Select(word => word.Text)),
    "the follow-up preview lyric matches the Verci reference recording");
Equal("💼", RendererHelpers.FindWordIcon("business"),
    "Visual can show the briefcase icon seen beside the reference word business");
Check(!RendererHelpers.HasStartedLyricAt(preview, TimeSpan.FromMilliseconds(100)),
    "the home preview can detect a live track before its first lyric");
Check(RendererHelpers.HasStartedLyricAt(preview, TimeSpan.FromMilliseconds(250)),
    "the home preview switches to live lyrics after the first timed word starts");
Check(preview[0].HasWordTiming && preview[0].Words.All(word => word.HasExplicitTiming),
    "the built-in preview retains word-by-word timing for style demonstrations");
var renderContext = new RenderContext
{
    Lines = preview,
    Position = TimeSpan.FromSeconds(2),
    Width = 960,
    Height = 540,
    LyricColor = SKColors.White,
    HighlightColor = SKColor.Parse("#FF5F57"),
    SecondaryColor = SKColor.Parse("#8E8E98"),
    Typeface = LyricTypeface.SegoeUiVariable,
    FontSize = 32,
    OverlayPosition = OverlayPosition.MiddleCenter,
    ElapsedSeconds = 1.7,
    IsPreview = true
};

var rendererChecks = new (string Name, ILyricRenderer Renderer)[]
{
    ("Codestyle", new CodestyleRenderer(false)),
    ("Codestyle Visual", new CodestyleRenderer(true)),
    ("Branches", new BranchesRenderer()),
    ("Constellation", new ConstellationRenderer()),
    ("Apple Design", new AppleDesignRenderer()),
    ("Native Design", new NativeDesignRenderer()),
    ("Native Design Map", new NativeDesignMapRenderer()),
    ("Ship", new ShipRenderer()),
    ("Kinetic Type", new KineticTypeRenderer()),
    ("Fisheye", new FisheyeRenderer()),
    ("Visual", new VisualRenderer()),
    ("Fisheye Visual", new FisheyeRenderer(true))
};

foreach (var (name, renderer) in rendererChecks)
{
    using var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, renderContext);
    canvas.Flush();
    bool hasInk = false;
    for (int y = 0; y < bitmap.Height && !hasInk; y += 2)
    for (int x = 0; x < bitmap.Width; x += 2)
        if (bitmap.GetPixel(x, y).Alpha > 0) { hasInk = true; break; }
    Check(hasInk, $"{name} renderer draws visible output for the demo lyric");
}

var responsiveLongLines = LyricsService.ParseLrc(
    "[00:00.00]supercalifragilisticexpialidociousmagnifiedline தமிழ் காதல் வானம் reaches beyond the quiet horizon",
    TimeSpan.FromSeconds(8));
var responsiveShortLines = LyricsService.ParseLrc("[00:00.00]வணக்கம்", TimeSpan.FromSeconds(8));
foreach (var (name, renderer) in rendererChecks.Where(item => item.Name is not
    "Native Design"))
{
    var longContext = MakeRenderContext(responsiveLongLines, TimeSpan.FromMilliseconds(700));
    Check(RenderHasInk(renderer, longContext, 320, 200),
        $"{name} keeps long mixed Latin and Tamil lyrics visible at a small viewport");
    Check(RenderHasInk(renderer, longContext, 1920, 1080),
        $"{name} remains visible after resizing to a large viewport");
    var shortContext = MakeRenderContext(responsiveShortLines, TimeSpan.FromMilliseconds(700));
    Check(RenderHasInk(renderer, shortContext, 320, 200),
        $"{name} keeps a short Tamil lyric visible at a small viewport");
}

var visualMotionLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>he <00:00.25>'bout <00:00.50>his <00:00.75>business
    [00:01.75]<00:01.75>then <00:02.20>the <00:02.60>city
    """, duration);
var visualRenderer = new VisualRenderer();
ulong visualBeforeWord = RenderSignature(visualRenderer,
    MakeRenderContext(visualMotionLines, TimeSpan.FromMilliseconds(720)));
ulong visualAtWord = RenderSignature(visualRenderer,
    MakeRenderContext(visualMotionLines, TimeSpan.FromMilliseconds(900)));
Check(visualBeforeWord != visualAtWord,
    "Visual focus and its active-word backing advance from Enhanced LRC timestamps");

var mapMotionLines = LyricsService.ParseLrc("""
    [00:00.00]first stop
    [00:02.00]second stop
    [00:04.00]third stop
    [00:06.00]fourth stop
    """, duration);
var mapRenderer = new NativeDesignMapRenderer();
ulong mapAtEntry = RenderSignature(mapRenderer,
    MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(2001)));
ulong mapDuringEntry = RenderSignature(mapRenderer,
    MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(2170)));
Check(mapAtEntry != mapDuringEntry,
    "Native Design Map animates the current lyric bubble at the line entrance");
var mapCueContext = MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(500));
var mapQuietContext = MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(4500));
var mapCardRegion = new SKRect(0f, 0f, 960f, 540f);
Check(RenderHasMapPin(new NativeDesignMapRenderer(), mapCueContext, 960, 540, mapCardRegion),
    "Native Design Map shows its place card on the opening phrase cue");
Check(RenderHasMapPin(new NativeDesignMapRenderer(), mapQuietContext, 960, 540, mapCardRegion),
    "Native Design Map keeps the location attachment in the recent message history");
Check(RenderSignature(new NativeDesignRenderer(), mapQuietContext) !=
      RenderSignature(new NativeDesignMapRenderer(), mapQuietContext),
    "Native Design Map retains the location attachment as later lyrics arrive");
ulong mapBeforeFade = RenderSignature(new NativeDesignMapRenderer(),
    MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(2200)));
ulong mapDuringFade = RenderSignature(new NativeDesignMapRenderer(),
    MakeRenderContext(mapMotionLines, TimeSpan.FromMilliseconds(2700)));
Check(mapBeforeFade != mapDuringFade,
    "Native Design Map continues animating the route while the attachment stays in the thread");

var chatMotionLines = LyricsService.ParseLrc("""
    [00:00.00]I can't move on, baby doll
    [00:02.00]Waitin' on calls
    [00:04.00]Flippin' through stations
    [00:06.00]I'm outclassed and
    [00:08.00]No longer waiting
    """, duration);
var fisheyeMotionLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>Girl <00:00.50>you <00:01.00>look <00:01.50>beautiful <00:02.00>tonight
    [00:03.00]<00:03.00>Stars <00:03.50>on <00:04.00>the <00:04.50>screen
    """, duration);
var mapReferenceLines = LyricsService.ParseLrc("""
    [00:00.00]Baby I like your style
    [00:02.00]Grips on your waist
    [00:04.00]Front way back
    [00:06.00]You know that I don't play
    """, duration);
var constellationReferenceLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>hoped <00:00.40>you <00:00.80>everything
    [00:02.00]<00:02.00>and <00:02.40>is <00:02.80>anything
    [00:04.00]<00:04.00>do <00:04.40>you <00:04.80>believe
    """, duration);

Equal("◉", RendererHelpers.FindWordIcon("look"),
    "Fisheye Visual has the eye icon seen beside the word look");
Equal("✦", RendererHelpers.FindWordIcon("beautiful"),
    "Fisheye Visual decorates beautiful with a sparkle");
ulong fisheyePlain = RenderSignature(new FisheyeRenderer(),
    MakeRenderContext(fisheyeMotionLines, TimeSpan.FromMilliseconds(1400)));
ulong fisheyeVisual = RenderSignature(new FisheyeRenderer(withIcons: true),
    MakeRenderContext(fisheyeMotionLines, TimeSpan.FromMilliseconds(1400)));
Check(fisheyePlain != fisheyeVisual,
    "Fisheye Visual adds semantic icons beside its magnified words");
ulong constellationWithHistory = RenderSignature(new ConstellationRenderer(),
    MakeRenderContext(constellationReferenceLines, TimeSpan.FromMilliseconds(3300)));
var constellationOnlyActive = LyricsService.ParseLrc("[00:02.80]anything", duration);
ulong constellationWithoutHistory = RenderSignature(new ConstellationRenderer(),
    MakeRenderContext(constellationOnlyActive, TimeSpan.FromMilliseconds(3300)));
Check(constellationWithHistory != constellationWithoutHistory,
    "Constellation lays out the full active phrase rather than a single focus word");
var constellationBounds = GetInkBounds(new ConstellationRenderer(),
    MakeRenderContext(constellationReferenceLines, TimeSpan.FromMilliseconds(3300)), 960, 540);
Check(constellationBounds.Width >= 900f && constellationBounds.Height >= 300f,
    "Constellation uses a broad, full-canvas lyric composition");

var longTrackLines = LyricsService.ParseLrc("[00:00.00]supercalifragilisticexpialidociousmagnifiedline", duration);
var shortTrackLines = LyricsService.ParseLrc("[00:00.00]Hi", duration);
var reusedNativeRenderer = new NativeDesignRenderer();
_ = RenderSignature(reusedNativeRenderer,
    MakeRenderContext(longTrackLines, TimeSpan.FromMilliseconds(250), 1.7));
ulong reusedAfterTrackChange = RenderSignature(reusedNativeRenderer,
    MakeRenderContext(shortTrackLines, TimeSpan.FromMilliseconds(250), 1.716));
ulong freshShortTrack = RenderSignature(new NativeDesignRenderer(),
    MakeRenderContext(shortTrackLines, TimeSpan.FromMilliseconds(250), 1.716));
Equal(freshShortTrack, reusedAfterTrackChange,
    "Native Design resets bubble spring state when the lyric list changes tracks");

var styleShowcaseLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>water <00:00.40>fire <00:00.80>heart <00:01.20>money <00:01.60>map <00:02.00>music <00:02.40>stars
    [00:04.00]<00:04.00>Streetlights <00:04.50>hum <00:04.90>when <00:05.20>you <00:05.50>walk <00:05.90>in
    """, TimeSpan.FromSeconds(10));
var styleShowcaseContext = new RenderContext
{
    Lines = styleShowcaseLines,
    Position = TimeSpan.FromMilliseconds(2200),
    Width = 960,
    Height = 540,
    LyricColor = SKColors.White,
    HighlightColor = SKColor.Parse("#FF5F57"),
    SecondaryColor = SKColor.Parse("#8E8E98"),
    Typeface = LyricTypeface.SfPro,
    FontSize = 32,
    OverlayPosition = OverlayPosition.MiddleCenter,
    ElapsedSeconds = 1.7,
    IsPreview = true
};
var distinctVisibleStyleSignatures = new HashSet<ulong>();
foreach (var (name, renderer) in rendererChecks.Where(check => check.Name != "Apple Design"))
{
    using var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    renderer.Render(canvas, styleShowcaseContext);
    canvas.Flush();
    Check(distinctVisibleStyleSignatures.Add(BitmapSignature(bitmap)),
        $"{name} produces a distinct timed composition for icon-bearing lyric content");
}

using (var constellationTypeface = RendererHelpers.ResolveTypeface(LyricTypeface.SfPro))
using (var constellationFont = new SKFont(constellationTypeface, 16f))
{
    var constellationLine = preview[4];
    float[] wordWidths = constellationLine.Words
        .Select(word => RendererHelpers.MeasureText(constellationFont, word.Text))
        .ToArray();
    var layout = ConstellationRenderer.BuildLayout(wordWidths, 960f, 540f, 16f,
        480f, 270f, 4);

    Equal(constellationLine.Words.Count, layout.Words.Count,
        "Constellation creates a star and label for each lyric word");
    var constrainedLayout = ConstellationRenderer.BuildLayout(
        Enumerable.Repeat(120f, 10).ToArray(), 960f, 540f, 16f, 480f, 270f, 4);
    Check(constrainedLayout.FontScale < 1f,
        "Constellation scales long labels to the space between its stars");
    for (int i = 0; i < layout.Words.Count; i++)
    {
        var bounds = layout.Words[i].LabelBounds;
        Check(bounds.Left >= 0f && bounds.Right <= 960f && bounds.Top >= 0f && bounds.Bottom <= 540f,
            $"Constellation label {i} remains inside the preview");
        for (int j = 0; j < i; j++)
        {
            var other = layout.Words[j].LabelBounds;
            bool overlaps = bounds.Left < other.Right && bounds.Right > other.Left
                && bounds.Top < other.Bottom && bounds.Bottom > other.Top;
            Check(!overlaps, $"Constellation labels {j} and {i} do not collide");
        }
    }
}

var morphLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>first <00:00.40>chart <00:00.80>settles
    [00:02.00]<00:02.00>second <00:02.40>chart <00:02.80>moves
    """, duration);
using (var morphTypeface = RendererHelpers.ResolveTypeface(LyricTypeface.SfPro))
using (var morphFont = new SKFont(morphTypeface, 16f))
{
    float[] firstWidths = morphLines[0].Words
        .Select(word => RendererHelpers.MeasureText(morphFont, word.Text)).ToArray();
    float[] secondWidths = morphLines[1].Words
        .Select(word => RendererHelpers.MeasureText(morphFont, word.Text)).ToArray();
    var fromLayout = ConstellationRenderer.BuildLayout(firstWidths, 960f, 540f, 16f, 480f, 270f, 0);
    var toLayout = ConstellationRenderer.BuildLayout(secondWidths, 960f, 540f, 16f, 480f, 270f, 1);
    var atStart = ConstellationRenderer.InterpolateLayout(fromLayout, toLayout, 0f);
    var atEnd = ConstellationRenderer.InterpolateLayout(fromLayout, toLayout, 1f);
    var justBeforeMid = ConstellationRenderer.InterpolateLayout(fromLayout, toLayout, 0.49f);
    var justAfterMid = ConstellationRenderer.InterpolateLayout(fromLayout, toLayout, 0.51f);
    Equal(fromLayout.Words[0].Star, atStart.Words[0].Star,
        "Constellation transition starts at the previous chart's first node");
    Equal(toLayout.Words[0].Star, atEnd.Words[0].Star,
        "Constellation transition settles at the next chart's first node");
    float midStep = MathF.Sqrt(
        MathF.Pow(justAfterMid.Words[0].Star.X - justBeforeMid.Words[0].Star.X, 2f)
        + MathF.Pow(justAfterMid.Words[0].Star.Y - justBeforeMid.Words[0].Star.Y, 2f));
    Check(midStep < 3f, "Constellation nodes move smoothly without a one-frame layout jump");
}

var branchTimingLines = LyricsService.ParseLrc("""
    [00:00.00]<00:00.00>first <00:01.00>branch <00:02.00>grows
    [00:04.00]next line
    """, TimeSpan.FromSeconds(10));
using (var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul))
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.Transparent);
    new BranchesRenderer().Render(canvas, new RenderContext
    {
        Lines = branchTimingLines,
        Position = TimeSpan.FromMilliseconds(1500),
        Width = 960,
        Height = 540,
        LyricColor = SKColors.White,
        HighlightColor = SKColor.Parse("#FF5F57"),
        SecondaryColor = SKColor.Parse("#8E8E98"),
        Typeface = LyricTypeface.SfPro,
        FontSize = 32,
        OverlayPosition = OverlayPosition.MiddleCenter,
        ElapsedSeconds = 1.7,
        IsPreview = true
    });
    canvas.Flush();

    bool litStemReachesBeyondTheCenter = false;
    for (int y = 190; y < 330 && !litStemReachesBeyondTheCenter; y++)
    for (int x = 570; x < 650; x++)
    {
        var pixel = bitmap.GetPixel(x, y);
        if (pixel.Red > 180 && pixel.Green < 130 && pixel.Blue < 140)
        {
            litStemReachesBeyondTheCenter = true;
            break;
        }
    }
    Check(litStemReachesBeyondTheCenter,
        "Branches grows a wide, word-timed stem beyond the center of the stage");
}

using (var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul))
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.Transparent);
    new CodestyleRenderer(withIcons: false).Render(canvas, renderContext);
    canvas.Flush();
    int accentPixels = 0;
    for (int y = 0; y < bitmap.Height; y++)
    for (int x = 0; x < bitmap.Width; x++)
    {
        var pixel = bitmap.GetPixel(x, y);
        if (pixel.Red > 200 && pixel.Green < 130 && pixel.Blue < 130) accentPixels++;
    }
    Check(accentPixels >= 300, "Codestyle draws a visible block cursor in its highlight color");
}

var codestyleStackLines = LyricsService.ParseLrc("""
    [00:00.20]a line behind the active line
    [00:02.00]the current lyric is being typed
    """, TimeSpan.FromSeconds(10));
using (var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul))
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.Transparent);
    new CodestyleRenderer(withIcons: false).Render(canvas, new RenderContext
    {
        Lines = codestyleStackLines,
        Position = TimeSpan.FromMilliseconds(2500),
        Width = 960,
        Height = 540,
        LyricColor = SKColors.White,
        HighlightColor = SKColor.Parse("#FF5F57"),
        SecondaryColor = SKColor.Parse("#8E8E98"),
        Typeface = LyricTypeface.SfPro,
        FontSize = 28,
        OverlayPosition = OverlayPosition.MiddleCenter,
        ElapsedSeconds = 1.7,
        IsPreview = true
    });
    canvas.Flush();
    bool hasBlurredPreviousLine = false;
    for (int y = 0; y < bitmap.Height / 2 && !hasBlurredPreviousLine; y++)
    for (int x = 0; x < bitmap.Width; x++)
        if (bitmap.GetPixel(x, y).Alpha > 0) { hasBlurredPreviousLine = true; break; }
    Check(hasBlurredPreviousLine, "Codestyle keeps the previous lyric above the active line");
}

// Exercise the startup preview's first frames at the selected 100% lyric size.
// Those frames reshape short text slices as the typing animation advances.
var startupPreview = LyricsService.GetPreviewTrack().Lines;
var codestyleRenderer = new CodestyleRenderer(withIcons: false);
using (var bitmap = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul))
using (var canvas = new SKCanvas(bitmap))
{
    for (int frame = 0; frame < 120; frame++)
    {
        canvas.Clear(SKColors.Transparent);
        codestyleRenderer.Render(canvas, new RenderContext
        {
            Lines = startupPreview,
            Position = TimeSpan.FromMilliseconds(200 + frame * 16),
            Width = 960,
            Height = 540,
            LyricColor = SKColors.White,
            HighlightColor = SKColor.Parse("#FF5F57"),
            SecondaryColor = SKColor.Parse("#8E8E98"),
            Typeface = LyricTypeface.SfPro,
            FontSize = 28,
            OverlayPosition = OverlayPosition.MiddleCenter,
            ElapsedSeconds = frame * 0.016,
            IsPreview = true
        });
    }
}
Check(true, "Codestyle preview survives 120 startup animation frames");

using (var englishTypeface = RendererHelpers.ResolveTypeface(LyricTypeface.SfPro))
using (var englishFont = new SKFont(englishTypeface, 32))
{
    Check(RendererHelpers.GetShapedGlyphCount(englishFont, "English lyric words") > 0,
        "HarfBuzz shapes English lyric text");
    Check(RendererHelpers.GetShapedGlyphCount(englishFont, "வணக்கம் உலகம்") > 0,
        "HarfBuzz shapes Tamil lyric text with the selected typeface's fallback");

    using var bitmap = new SKBitmap(720, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
    RendererHelpers.DrawText(canvas, "English lyric words", 24, 56, englishFont, paint);
    RendererHelpers.DrawText(canvas, "வணக்கம் உலகம்", 24, 120, englishFont, paint);
    canvas.Flush();
    int englishPixels = 0;
    int tamilPixels = 0;
    for (int y = 0; y < bitmap.Height; y += 2)
    for (int x = 0; x < bitmap.Width; x += 2)
    {
        if (bitmap.GetPixel(x, y).Alpha == 0) continue;
        if (y < 80) englishPixels++;
        else tamilPixels++;
    }
    Check(englishPixels > 100, "Skia rasterizes English lyric glyphs");
    Check(tamilPixels > 100,
        "Skia rasterizes Tamil lyric glyphs with the selected typeface's fallback");
}

foreach (var typefaceChoice in new[]
{
    LyricTypeface.SfPro,
    LyricTypeface.SfRounded,
    LyricTypeface.NewYork,
    LyricTypeface.HelveticaNeue,
    LyricTypeface.AvenirNext,
    LyricTypeface.Futura,
    LyricTypeface.Didot
})
{
    Console.WriteLine($"Shaping with {typefaceChoice}");
    using var typeface = RendererHelpers.ResolveTypeface(typefaceChoice);
    using var font = new SKFont(typeface, 32);
    Check(RendererHelpers.GetShapedGlyphCount(font, "The words drift across the screen") > 0,
        $"HarfBuzz shapes lyric text with {typefaceChoice}");
}

GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
foreach (var typefaceChoice in new[]
{
    LyricTypeface.SfPro,
    LyricTypeface.SfRounded,
    LyricTypeface.NewYork,
    LyricTypeface.HelveticaNeue,
    LyricTypeface.AvenirNext,
    LyricTypeface.Futura,
    LyricTypeface.Didot
})
{
    using var typeface = RendererHelpers.ResolveTypeface(typefaceChoice);
    using var font = new SKFont(typeface, 24);
    Check(RendererHelpers.GetShapedGlyphCount(font, "After collection, lyrics still shape") > 0,
        $"HarfBuzz retains safe font data after collection for {typefaceChoice}");
    Check(RendererHelpers.GetShapedGlyphCount(font, "வணக்கம் உலகம்") > 0,
        $"HarfBuzz shapes Tamil with {typefaceChoice} or its script fallback");

    using var tamilBitmap = new SKBitmap(480, 96, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var tamilCanvas = new SKCanvas(tamilBitmap);
    tamilCanvas.Clear(SKColors.Transparent);
    using var tamilPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
    RendererHelpers.DrawText(tamilCanvas, "வணக்கம் உலகம்", 16, 62, font, tamilPaint);
    tamilCanvas.Flush();
    int tamilPixels = 0;
    for (int y = 0; y < tamilBitmap.Height; y += 2)
    for (int x = 0; x < tamilBitmap.Width; x += 2)
        if (tamilBitmap.GetPixel(x, y).Alpha > 0) tamilPixels++;
    Check(tamilPixels > 100,
        $"Skia rasterizes Tamil with {typefaceChoice} or its script fallback after collection");
}

var refreshGate = new CoalescingRefreshGate();
Check(refreshGate.TryEnter(), "the first media refresh acquires the single-flight gate");
Check(!refreshGate.TryEnter(), "an overlapping media refresh is deferred");
Check(!refreshGate.TryEnter(), "multiple overlapping SMTC notifications coalesce");
Check(refreshGate.ExitAndCheckPending(), "a deferred SMTC notification requests one follow-up refresh");
Check(refreshGate.TryEnter(), "the follow-up refresh acquires the released gate");
Check(!refreshGate.ExitAndCheckPending(), "a drained media refresh queue does not request extra work");

Check(TrayPolicy.ShouldHideOnClose(true, true, false), "tray-enabled close hides the window");
Check(!TrayPolicy.ShouldHideOnClose(true, false, false), "close shuts down when the tray icon is disabled");
Check(!TrayPolicy.ShouldHideOnClose(false, true, false), "close shuts down when minimize-to-tray is disabled");
Check(!TrayPolicy.ShouldHideOnClose(true, true, true), "explicit Quit always shuts down");

// Grapheme-safe splitting (Tamil + emoji) must never slice combining marks or surrogate pairs
Equal(2, RendererHelpers.CountGraphemes("நான்"), "Tamil word 'நான்' has 2 grapheme clusters (நா + ன்)");
Equal("நா", RendererHelpers.GetGraphemePrefix("நான்", 1), "Tamil prefix preserves combining vowel sign");
Equal(2, RendererHelpers.CountGraphemes("🔥✨"), "Emoji sequence counts 2 grapheme clusters");
Equal("🔥", RendererHelpers.GetGraphemePrefix("🔥✨", 1), "Emoji prefix does not split UTF-16 surrogate pair");

// Plain LRC proportional fallback word timing spreads words across line duration
var plainFallbackLines = LyricsService.ParseLrc("""
    [00:01.00]first second third fourth
    [00:05.00]next line
    """, TimeSpan.FromSeconds(10));
float firstMid = RendererHelpers.WordProgress(plainFallbackLines[0], 0, TimeSpan.FromMilliseconds(1400));
float lastEarly = RendererHelpers.WordProgress(plainFallbackLines[0], 3, TimeSpan.FromMilliseconds(1400));
Check(firstMid > 0f && lastEarly == 0f, "plain LRC fallback activates earlier words before later words");

// Damped spring converges cleanly toward target
float springVal = 0f, springVel = 0f;
for (int step = 0; step < 60; step++)
    RendererHelpers.StepSpring(ref springVal, ref springVel, 100f, 280f, 0.82f, 0.016f);
Check(MathF.Abs(springVal - 100f) < 1f, "StepSpring converges to target within 1 second");

// All updated renderers render Tamil plain LRC cleanly without throwing
using (var smokeBmp = new SKBitmap(960, 540, SKColorType.Rgba8888, SKAlphaType.Premul))
using (var smokeCanvas = new SKCanvas(smokeBmp))
{
    var tamilLines = LyricsService.ParseLrc("[00:01.00]நான் உன்னை காதலிக்கிறேன்", TimeSpan.FromSeconds(8));
    var tamilCtx = new RenderContext
    {
        Lines = tamilLines,
        Position = TimeSpan.FromMilliseconds(1600),
        Width = 960,
        Height = 540,
        LyricColor = SKColors.White,
        HighlightColor = SKColor.Parse("#FF5F57"),
        SecondaryColor = SKColor.Parse("#8E8E98"),
        Typeface = LyricTypeface.SfPro,
        FontSize = 28,
        OverlayPosition = OverlayPosition.MiddleCenter,
        ElapsedSeconds = 1.6,
        IsPreview = true
    };
    ILyricRenderer[] allRenderers =
    [
        new NativeDesignRenderer(),
        new CodestyleRenderer(true),
        new FisheyeRenderer(true),
        new VisualRenderer(),
        new ShipRenderer(),
        new BranchesRenderer(),
        new ConstellationRenderer(),
    ];
    foreach (var r in allRenderers)
    {
        smokeCanvas.Clear(SKColors.Transparent);
        r.Render(smokeCanvas, tamilCtx);
    }
    Check(true, "all updated renderers render Tamil plain LRC without error");

    // Measure average frame time across 120 frames per renderer (budget < 16.6 ms for 60 fps)
    var sw = System.Diagnostics.Stopwatch.StartNew();
    foreach (var r in allRenderers)
    {
        sw.Restart();
        for (int f = 0; f < 120; f++)
        {
            smokeCanvas.Clear(SKColors.Transparent);
            r.Render(smokeCanvas, tamilCtx);
        }
        sw.Stop();
        double avgMs = sw.Elapsed.TotalMilliseconds / 120.0;
        Check(avgMs < 16.6, $"{r.GetType().Name} stays under 16.6 ms/frame budget ({avgMs:F2} ms)");
    }

    // Verify visibility (non-empty rendered pixels) across short, very long, and 1920x1080 viewports
    var edgeLines = LyricsService.ParseLrc("""
        [00:00.50]hi
        [00:02.00]this is an extraordinarily long lyric line with many words that must wrap or fit cleanly without disappearing off screen
        [00:06.00]driving through the city tonight
        """, TimeSpan.FromSeconds(12));

    ILyricRenderer[] visibilityRenderers =
    [
        new NativeDesignRenderer(),
        new NativeDesignMapRenderer(),
        new CodestyleRenderer(false),
        new CodestyleRenderer(true),
        new FisheyeRenderer(false),
        new FisheyeRenderer(true),
        new VisualRenderer(),
        new ShipRenderer(),
        new BranchesRenderer(),
        new ConstellationRenderer(),
    ];

    foreach (var (vw, vh) in new[] { (480, 360), (1920, 1080) })
    {
        using var vpBmp = new SKBitmap(vw, vh, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var vpCanvas = new SKCanvas(vpBmp);
        foreach (var timeMs in new[] { 700, 2600, 6600 })
        {
            var vpCtx = new RenderContext
            {
                Lines = edgeLines,
                Position = TimeSpan.FromMilliseconds(timeMs),
                Width = vw,
                Height = vh,
                LyricColor = SKColors.White,
                HighlightColor = SKColor.Parse("#FF5F57"),
                SecondaryColor = SKColor.Parse("#8E8E98"),
                Typeface = LyricTypeface.SfPro,
                FontSize = 28,
                OverlayPosition = OverlayPosition.BottomCenter,
                ElapsedSeconds = timeMs / 1000.0,
                IsPreview = true
            };
            foreach (var r in visibilityRenderers)
            {
                vpCanvas.Clear(SKColors.Transparent);
                r.Render(vpCanvas, vpCtx);
                var span = vpBmp.GetPixelSpan();
                bool hasVisiblePixel = false;
                for (int p = 3; p < span.Length; p += 16)
                {
                    if (span[p] > 10) { hasVisiblePixel = true; break; }
                }
                Check(hasVisiblePixel, $"{r.GetType().Name} renders visible pixels at {vw}x{vh} t={timeMs}ms");
            }
        }
    }
}

if (args.Length == 2 && args[0] == "--render-audit")
{
    string auditDirectory = Path.GetFullPath(args[1]);
    Directory.CreateDirectory(auditDirectory);
    WriteRenderAuditImage(auditDirectory, "visual", new VisualRenderer(),
        visualMotionLines, TimeSpan.FromMilliseconds(1550));
    WriteRenderAuditImage(auditDirectory, "native-design", new NativeDesignRenderer(),
        chatMotionLines, TimeSpan.FromMilliseconds(7900));
    WriteRenderAuditImage(auditDirectory, "native-design-map", new NativeDesignMapRenderer(),
        mapReferenceLines, TimeSpan.FromMilliseconds(4500));
    WriteRenderAuditImage(auditDirectory, "native-design-map-cue", new NativeDesignMapRenderer(),
        mapReferenceLines, TimeSpan.FromMilliseconds(500));
    WriteRenderAuditImage(auditDirectory, "native-design-map-quiet", new NativeDesignMapRenderer(),
        mapReferenceLines, TimeSpan.FromMilliseconds(2500));
    WriteRenderAuditImage(auditDirectory, "alignment-native-design", new NativeDesignRenderer(),
        mapReferenceLines, TimeSpan.FromMilliseconds(7000));
    WriteRenderAuditImage(auditDirectory, "alignment-native-design-map", new NativeDesignMapRenderer(),
        mapReferenceLines, TimeSpan.FromMilliseconds(7000));
    WriteRenderAuditImage(auditDirectory, "fisheye", new FisheyeRenderer(),
        fisheyeMotionLines, TimeSpan.FromMilliseconds(1400));
    WriteRenderAuditImage(auditDirectory, "fisheye-visual", new FisheyeRenderer(withIcons: true),
        fisheyeMotionLines, TimeSpan.FromMilliseconds(1400));
    WriteRenderAuditImage(auditDirectory, "constellation", new ConstellationRenderer(),
        constellationReferenceLines, TimeSpan.FromMilliseconds(3300));
    foreach (var (name, renderer) in rendererChecks.Where(item => item.Name is not
        "Native Design"))
    {
        string safeName = "style-" + string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-'));
        WriteRenderAuditImage(auditDirectory, safeName, renderer, styleShowcaseLines, TimeSpan.FromMilliseconds(2200));
    }
}

if (args.Length == 2 && args[0] == "--render-sequences")
{
    string sequenceDirectory = Path.GetFullPath(args[1]);
    WriteRenderAuditSequence(sequenceDirectory, "visual", new VisualRenderer(), visualMotionLines, 6.0);
    WriteRenderAuditSequence(sequenceDirectory, "native-design", new NativeDesignRenderer(), chatMotionLines, 8.0);
    WriteRenderAuditSequence(sequenceDirectory, "native-design-map", new NativeDesignMapRenderer(), mapReferenceLines, 8.0);
    WriteRenderAuditSequence(sequenceDirectory, "fisheye", new FisheyeRenderer(), fisheyeMotionLines, 6.0);
    WriteRenderAuditSequence(sequenceDirectory, "fisheye-visual", new FisheyeRenderer(withIcons: true), fisheyeMotionLines, 6.0);
    WriteRenderAuditSequence(sequenceDirectory, "constellation", new ConstellationRenderer(), constellationReferenceLines, 6.0);
}

Console.WriteLine($"Passed {assertions} parser, renderer, and tray-policy assertions.");

namespace Verci.Models
{
    public sealed class TrackInfo
    {
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string Album { get; init; } = "";
        public byte[]? AlbumArtBytes { get; init; }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; init; }
        public bool IsPlaying { get; set; }
        public MediaSource Source { get; init; }
    }

    public enum MediaSource { None, Spotify, AppleMusic }
}
