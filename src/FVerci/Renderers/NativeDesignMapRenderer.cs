using SkiaSharp;

namespace Verci.Renderers;

/// <summary>
/// Native Design's location style renders each location as an attachment in
/// its lyric message. The attachment therefore stays in the chat history and
/// scrolls with that message instead of shrinking away after the next lyric.
/// </summary>
public sealed class NativeDesignMapRenderer : ILyricRenderer
{
	private readonly NativeDesignRenderer _thread = new(includeMapCards: true);

	public void Render(SKCanvas canvas, RenderContext ctx)
	{
		_thread.Render(canvas, ctx);
	}
}
