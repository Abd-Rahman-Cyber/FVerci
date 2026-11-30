using System;
using System.Collections.Generic;
using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

public sealed class NativeDesignRenderer(bool includeMapCards = false) : ILyricRenderer
{
	private static readonly string[] MapCueWords =
	[
		"city", "street", "road", "home", "town", "world", "drive",
		"way", "here", "there", "away", "back", "tokyo", "york", "barcelona"
	];

	private readonly bool _includeMapCards = includeMapCards;
	private const float BubbleRadius = 18f;

	private const float BubbleEntryMs = 300f;

	private const float WordPopMs = 160f;

	private const double WordRevealLeadMs = 100.0;

	private const float SpringStiffness = 280f;

	private const float SpringDamping = 0.82f;

	private static readonly SKColor OutgoingBlue = SKColor.Parse("#2F6BFF");

	private static readonly SKColor IncomingGrey = new SKColor(11, 11, 11, 238);

	private static readonly SKColor TypingPillBg = new SKColor(38, 38, 44, 150);

	private static readonly SKColor TimestampColor = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 145);

	private readonly SKPaint _outgoingPaint = new SKPaint
	{
		IsAntialias = true,
		Color = OutgoingBlue
	};

	private readonly SKPaint _incomingPaint = new SKPaint
	{
		IsAntialias = true,
		Color = IncomingGrey
	};

	private readonly SKPaint _typingPaint = new SKPaint
	{
		IsAntialias = true,
		Color = TypingPillBg,
		MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.2f)
	};

	private readonly SKPaint _dotPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _stampPaint = new SKPaint
	{
		IsAntialias = true,
		Color = TimestampColor
	};

	private readonly SKPaint _textPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _mapBgPaint = new SKPaint { IsAntialias = true };
	private readonly SKPaint _mapBlockPaint = new SKPaint { IsAntialias = true };
	private readonly SKPaint _mapRoadPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
	private readonly SKPaint _mapRouteDimPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
	private readonly SKPaint _mapRoutePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
	private readonly SKPaint _mapPinPaint = new SKPaint { IsAntialias = true };
	private readonly SKPaint _mapBeaconPaint = new SKPaint { IsAntialias = true };
	private readonly SKPaint _mapSubPaint = new SKPaint { IsAntialias = true };

	private IReadOnlyList<LyricLine>? _lastLines;

	private int _lastLineCount = -1;

	private TimeSpan _lastPos = TimeSpan.Zero;

	private double _lastElapsed;

	private float _scrollOffset;

	private float _scrollVel;

	private float _activeBubbleW;

	private float _activeBubbleWVel;

	private float _activeBubbleH;

	private float _activeBubbleHVel;

	private int _lastActiveIdx = -1;

	public void Render(SKCanvas canvas, RenderContext ctx)
	{
		int active = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
		if (active < 0)
		{
			return;
		}
		float dt = (float)(ctx.ElapsedSeconds - _lastElapsed);
		_lastElapsed = ctx.ElapsedSeconds;
		bool jumped = _lastLines != ctx.Lines || _lastLineCount != ctx.Lines.Count || Math.Abs((ctx.Position - _lastPos).TotalMilliseconds) > 650.0 || dt <= 0f || dt > 0.25f;
		_lastLines = ctx.Lines;
		_lastLineCount = ctx.Lines.Count;
		_lastPos = ctx.Position;
		TimeSpan revealPosition = ctx.Position + TimeSpan.FromMilliseconds(WordRevealLeadMs);
		using SKTypeface typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
		float fontSize = Math.Clamp(ctx.FontSize * 0.64f, 12f, 34f);
		using SKFont font = new SKFont(typeface, fontSize);
		using SKFont small = new SKFont(typeface, Math.Clamp(fontSize * 0.56f, 9.5f, 15f));
		float padX = fontSize * 0.68f;
		float padY = fontSize * 0.44f;
		float lineStep = fontSize * 1.24f;
		float gap = fontSize * 0.46f;
		float threadLeft = ctx.Width * 0.22f;
		float threadRight = Math.Min(ctx.Width - 20f, ctx.Width * 0.86f);
		float threadWidth = Math.Max(180f, threadRight - threadLeft);
		float maxBubbleW = Math.Min(threadWidth * 0.78f, fontSize * 16.5f);
		float spaceW = RendererHelpers.MeasureText(font, " ");
		int first = Math.Max(0, active - 3);
		int last = active;
		List<(int, bool, float, float, float, List<List<(int, string, float, float, float)>>)> layouts = new();
		float totalHeight = 0f;
		float fullMapH = _includeMapCards ? Math.Clamp(ctx.Height * 0.16f, 76f, 120f) : 0f;
		for (int i = first; i <= last; i++)
		{
			LyricLine line = ctx.Lines[i];
			if (line.IsInstrumental || line.Words.Count == 0)
			{
				continue;
			}
			bool isOutgoing = i % 2 == 1;
			bool isMapBubble = _includeMapCards && IsMapLine(line, i);
			float bubbleMapH = 0f;
			if (isMapBubble)
			{
				// Keep the location attachment at full size while its lyric bubble moves
				// through the recent message history, like every other chat message.
				bubbleMapH = fullMapH;
			}

			int visibleWordCount = line.Words.Count;
			if (i == active)
			{
				visibleWordCount = 0;
				for (int w = 0; w < line.Words.Count && RendererHelpers.WordProgress(line, w, revealPosition) > 0f; w++)
				{
					visibleWordCount = w + 1;
				}
				visibleWordCount = Math.Max(1, visibleWordCount);
			}
			List<List<(int, string, float, float, float)>> rows = LayoutWrappedWords(line, visibleWordCount, font, spaceW, maxBubbleW - padX * 2f, lineStep, out var contentW);
			float targetW = Math.Clamp(contentW + padX * 2f, fontSize * 2.4f, maxBubbleW);
			if (bubbleMapH > 4f)
			{
				targetW = Math.Max(targetW, Math.Min(maxBubbleW, Math.Max(220f, fontSize * 12f)));
			}
			float targetH = (float)rows.Count * lineStep + padY * 2f + bubbleMapH;
			if (i == active)
			{
				if (jumped || _lastActiveIdx != active)
				{
					_activeBubbleW = targetW;
					_activeBubbleH = targetH;
					_activeBubbleWVel = 0f;
					_activeBubbleHVel = 0f;
				}
				else
				{
					RendererHelpers.StepSpring(ref _activeBubbleW, ref _activeBubbleWVel, targetW, 280f, 0.82f, dt);
					RendererHelpers.StepSpring(ref _activeBubbleH, ref _activeBubbleHVel, targetH, 280f, 0.82f, dt);
				}
				targetW = Math.Max(targetW, _activeBubbleW);
				targetH = Math.Max(targetH, _activeBubbleH);
			}
			layouts.Add((i, isOutgoing, targetW, targetH, bubbleMapH, rows));
			totalHeight += targetH + gap;
		}
		if (layouts.Count == 0)
		{
			return;
		}
		if (jumped || _lastActiveIdx != active)
		{
			float num;
			if (layouts.Count <= 1 || jumped)
			{
				num = 0f;
			}
			else
			{
				num = layouts[layouts.Count - 1].Item4 + gap;
			}
			float entryOffset = num;
			_scrollOffset = entryOffset;
			_scrollVel = 0f;
			_lastActiveIdx = active;
		}
		else
		{
			RendererHelpers.StepSpring(ref _scrollOffset, ref _scrollVel, 0f, 280f, 0.82f, dt);
		}
		float threadBottom = ctx.Height * 0.72f + (_includeMapCards ? 24f : 0f);
		float threadTop = Math.Max(28f, threadBottom - totalHeight);
		RendererHelpers.DrawText(canvas, "Today 3:47 PM", threadLeft + threadWidth * 0.5f - RendererHelpers.MeasureText(small, "Today 3:47 PM") * 0.5f, Math.Max(18f, threadTop - fontSize * 0.55f), small, _stampPaint);
		float cursorY = threadTop + _scrollOffset;
		float fadeTopEdge = threadTop + fontSize * 1.4f;
		for (int b = 0; b < layouts.Count; b++)
		{
			var item = layouts[b];
			LyricLine line2 = ctx.Lines[item.Item1];
			bool isActive = item.Item1 == active;
			float entryT = (isActive ? RendererHelpers.EaseOutCubic(RendererHelpers.LineEntranceProgress(line2, ctx.Position, 300.0)) : 1f);
			float entryY = (isActive ? ((1f - entryT) * 18f) : 0f);
			float entryScale = (isActive ? RendererHelpers.Lerp(0.92f, 1f, entryT) : 1f);
			float topFade = ((cursorY < fadeTopEdge) ? RendererHelpers.Clamp01((cursorY + item.Item4 - threadTop) / Math.Max(1f, item.Item4 + fontSize)) : 1f);
			byte groupAlpha = (byte)Math.Round(255f * entryT * topFade);
			if (groupAlpha < 6)
			{
				cursorY += item.Item4 + gap;
				continue;
			}
			float bx = (item.Item2 ? (threadRight - item.Item3) : threadLeft);
			float by = cursorY + entryY;
			float anchorX = (item.Item2 ? (bx + item.Item3) : bx);
			float anchorY = by + item.Item4;
			canvas.Save();
			if (entryScale < 0.999f)
			{
				canvas.Translate(anchorX, anchorY);
				canvas.Scale(entryScale, entryScale);
				canvas.Translate(0f - anchorX, 0f - anchorY);
			}
			SKRect bubbleRect = new SKRect(bx, by, bx + item.Item3, by + item.Item4);
			float radius = Math.Min(18f, item.Item4 * 0.46f);
			SKPaint bubblePaint = (item.Item2 ? _outgoingPaint : _incomingPaint);
			bubblePaint.Color = (item.Item2 ? OutgoingBlue : IncomingGrey).WithAlpha((byte)Math.Round((float)(item.Item2 ? 245 : 232) * ((float)(int)groupAlpha / 255f)));
			bool isLastInGroup = b == layouts.Count - 1 || layouts[b + 1].Item2 != item.Item2;
			canvas.DrawRoundRect(bubbleRect, radius, radius, bubblePaint);
			if (isLastInGroup)
			{
				DrawBubbleTail(canvas, bubbleRect, item.Item2, bubblePaint);
			}
			if (item.Item5 > 4f)
			{
				DrawInlineMap(canvas, bubbleRect, item.Item5, line2, small, ctx.Position, ctx.ElapsedSeconds, groupAlpha);
			}
			float textStartX = bx + padX;
			float textStartY = by + item.Item5 + padY + fontSize * 0.86f;
			foreach (List<(int, string, float, float, float)> row in item.Item6)
			{
				foreach (var w2 in row)
				{
					LyricWord word = line2.Words[w2.Item1];
					float revealProgress = (isActive ? RendererHelpers.WordProgress(line2, w2.Item1, revealPosition) : 1f);
					float animationProgress = (isActive ? RendererHelpers.WordProgress(line2, w2.Item1, ctx.Position) : 1f);
					if (isActive && revealProgress <= 0f)
					{
						continue;
					}
					float wx = textStartX + w2.Item3;
					float wy = textStartY + w2.Item4;
					float popScale = 1f;
					if (isActive && animationProgress > 0f)
					{
						double wordElapsedMs = (ctx.Position - word.StartTime).TotalMilliseconds;
						if (!word.HasExplicitTiming)
						{
							wordElapsedMs = animationProgress * 160f;
						}
						float popT = RendererHelpers.Clamp01((float)(wordElapsedMs / 160.0));
						if (popT < 1f)
						{
							popScale = RendererHelpers.Lerp(1.18f, 1f, RendererHelpers.EaseOutBack(popT, 1.08f));
						}
					}
					byte textAlpha = (byte)Math.Round((isActive ? 255f : 205f) * ((float)(int)groupAlpha / 255f));
					_textPaint.Color = SKColors.White.WithAlpha(textAlpha);
					if (popScale > 1.002f)
					{
						float cx = wx + w2.Item5 * 0.5f;
						float cy = wy - fontSize * 0.3f;
						canvas.Save();
						canvas.Translate(cx, cy);
						canvas.Scale(popScale, popScale);
						canvas.Translate(0f - cx, 0f - cy);
						RendererHelpers.DrawText(canvas, w2.Item2, wx, wy, font, _textPaint);
						canvas.Restore();
					}
					else
					{
						RendererHelpers.DrawText(canvas, w2.Item2, wx, wy, font, _textPaint);
					}
				}
			}
			canvas.Restore();
			cursorY += item.Item4 + gap;
		}
		if (active + 1 < ctx.Lines.Count)
		{
			float pillW = fontSize * 2.6f;
			float pillH = fontSize * 1.25f;
			float px = (((active + 1) % 2 == 1) ? (threadRight - pillW) : threadLeft);
			float py = cursorY + 2f;
			canvas.DrawRoundRect(new SKRect(px, py, px + pillW, py + pillH), pillH * 0.5f, pillH * 0.5f, _typingPaint);
			for (int d = 0; d < 3; d++)
			{
				float dotPulse = RendererHelpers.Pulse(ctx.ElapsedSeconds - (double)d * 0.16, 1.4);
				_dotPaint.Color = new SKColor(220, 224, 232, (byte)Math.Round(RendererHelpers.Lerp(70f, 175f, dotPulse)));
				float dx = px + pillW * (0.28f + (float)d * 0.22f);
				float dy = py + pillH * 0.5f - dotPulse * 1.8f;
				canvas.DrawCircle(dx, dy, Math.Max(2f, fontSize * 0.11f), _dotPaint);
			}
		}
	}

	private static List<List<(int WordIdx, string Text, float X, float Y, float W)>> LayoutWrappedWords(LyricLine line, int count, SKFont font, float spaceW, float maxContentW, float lineStep, out float widestRow)
	{
		List<List<(int, string, float, float, float)>> rows = new List<List<(int, string, float, float, float)>>();
		List<(int, string, float, float, float)> currentRow = new List<(int, string, float, float, float)>();
		float x = 0f;
		float y = 0f;
		widestRow = 0f;
		for (int i = 0; i < count; i++)
		{
			string text = line.Words[i].Text;
			float w = RendererHelpers.MeasureText(font, text);
			if (currentRow.Count > 0 && x + spaceW + w > maxContentW)
			{
				widestRow = Math.Max(widestRow, x);
				rows.Add(currentRow);
				currentRow = new List<(int, string, float, float, float)>();
				x = 0f;
				y += lineStep;
			}
			if (currentRow.Count > 0)
			{
				x += spaceW;
			}
			currentRow.Add((i, text, x, y, w));
			x += w;
		}
		if (currentRow.Count > 0)
		{
			widestRow = Math.Max(widestRow, x);
			rows.Add(currentRow);
		}
		return rows;
	}

	private static void DrawBubbleTail(SKCanvas canvas, SKRect rect, bool isOutgoing, SKPaint paint)
	{
		using SKPath tail = new SKPath();
		if (isOutgoing)
		{
			float x = rect.Right;
			float y = rect.Bottom;
			tail.MoveTo(x - 10f, y - 2f);
			tail.QuadTo(x + 2f, y + 2f, x + 5f, y);
			tail.QuadTo(x - 1f, y - 6f, x - 2f, y - 12f);
			tail.Close();
		}
		else
		{
			float x2 = rect.Left;
			float y2 = rect.Bottom;
			tail.MoveTo(x2 + 10f, y2 - 2f);
			tail.QuadTo(x2 - 2f, y2 + 2f, x2 - 5f, y2);
			tail.QuadTo(x2 + 1f, y2 - 6f, x2 + 2f, y2 - 12f);
			tail.Close();
		}
		canvas.DrawPath(tail, paint);
	}

	private static bool IsMapLine(LyricLine line, int lineIndex)
	{
		if (lineIndex % 4 == 0) return true;
		foreach (var word in line.Words)
		{
			string clean = word.Text.Trim(',', '.', '!', '?', ';', ':', '(', ')', '"', '\'');
			for (int i = 0; i < MapCueWords.Length; i++)
			{
				if (clean.Equals(MapCueWords[i], StringComparison.OrdinalIgnoreCase))
					return true;
			}
		}
		return false;
	}

	private void DrawInlineMap(SKCanvas canvas, SKRect bubbleRect, float mapH, LyricLine line,
		SKFont subFont, TimeSpan position, double elapsedSeconds, byte groupAlpha)
	{
		float vis = groupAlpha / 255f;
		var mapRect = new SKRect(bubbleRect.Left, bubbleRect.Top, bubbleRect.Right, bubbleRect.Top + mapH);
		float radius = Math.Min(18f, bubbleRect.Height * 0.46f);
		var clip = new SKRoundRect(bubbleRect, radius);

		canvas.Save();
		canvas.ClipRoundRect(clip, SKClipOperation.Intersect, true);
		canvas.ClipRect(mapRect);

		_mapBgPaint.Color = new SKColor(24, 35, 58, (byte)Math.Round(240f * vis));
		canvas.DrawRect(mapRect, _mapBgPaint);

		double lineElapsedMs = Math.Max(0.0, (position - line.StartTime).TotalMilliseconds);
		double lineDurationMs = Math.Max(1400.0, (line.EndTime - line.StartTime).TotalMilliseconds);
		float travelT = RendererHelpers.SmoothStep((float)Math.Clamp(lineElapsedMs / Math.Max(700.0, lineDurationMs * 0.86), 0.0, 1.0));
		float panX = RendererHelpers.Lerp(8f, -10f, travelT);
		float panY = RendererHelpers.Lerp(4f, -5f, travelT);

		_mapBlockPaint.Color = new SKColor(34, 62, 68, (byte)Math.Round(120f * vis));
		canvas.DrawRoundRect(new SKRect(mapRect.Left + mapRect.Width * 0.14f + panX, mapRect.Top + mapH * 0.16f + panY,
			mapRect.Left + mapRect.Width * 0.36f + panX, mapRect.Top + mapH * 0.48f + panY), 5f, 5f, _mapBlockPaint);
		canvas.DrawRoundRect(new SKRect(mapRect.Left + mapRect.Width * 0.56f + panX, mapRect.Top + mapH * 0.45f + panY,
			mapRect.Left + mapRect.Width * 0.82f + panX, mapRect.Top + mapH * 0.82f + panY), 6f, 6f, _mapBlockPaint);

		_mapRoadPaint.Color = new SKColor(180, 205, 235, (byte)Math.Round(38f * vis));
		_mapRoadPaint.StrokeWidth = 1.3f;
		for (int g = 1; g <= 3; g++)
		{
			float gx = mapRect.Left + mapRect.Width * (g * 0.24f) + panX;
			float gy = mapRect.Top + mapH * (g * 0.25f) + panY;
			canvas.DrawLine(gx, mapRect.Top - 8f, gx - 14f, mapRect.Bottom + 8f, _mapRoadPaint);
			canvas.DrawLine(mapRect.Left - 8f, gy, mapRect.Right + 8f, gy + 8f, _mapRoadPaint);
		}

		var startPt = new SKPoint(mapRect.Left + mapRect.Width * 0.16f + panX, mapRect.Top + mapH * 0.72f + panY);
		var endPt = new SKPoint(mapRect.Left + mapRect.Width * 0.82f + panX, mapRect.Top + mapH * 0.30f + panY);
		using var routePath = new SKPath();
		routePath.MoveTo(startPt);
		routePath.CubicTo(
			mapRect.Left + mapRect.Width * 0.36f + panX, mapRect.Top + mapH * 0.18f + panY,
			mapRect.Left + mapRect.Width * 0.58f + panX, mapRect.Top + mapH * 0.82f + panY,
			endPt.X, endPt.Y);

		_mapRouteDimPaint.Color = new SKColor(95, 135, 195, (byte)Math.Round(75f * vis));
		_mapRouteDimPaint.StrokeWidth = 2.6f;
		canvas.DrawPath(routePath, _mapRouteDimPaint);

		SKPoint travelerPt = endPt;
		using (var measure = new SKPathMeasure(routePath, false))
		using (var partial = new SKPath())
		{
			if (measure.Length > 0f)
			{
				float dist = measure.Length * travelT;
				if (dist > 0.5f && measure.GetSegment(0f, dist, partial, true))
				{
					_mapRoutePaint.Color = SKColor.Parse("#4DA3FF").WithAlpha((byte)Math.Round(245f * vis));
					_mapRoutePaint.StrokeWidth = 3f;
					canvas.DrawPath(partial, _mapRoutePaint);
				}
				measure.GetPosition(dist, out travelerPt);
			}
		}

		float pulse = RendererHelpers.Pulse(elapsedSeconds, 1.8);
		_mapBeaconPaint.Color = SKColor.Parse("#2F6BFF").WithAlpha((byte)Math.Round(RendererHelpers.Lerp(50f, 135f, pulse) * vis));
		canvas.DrawCircle(travelerPt, RendererHelpers.Lerp(6f, 12f, pulse), _mapBeaconPaint);
		_mapBeaconPaint.Color = SKColors.White.WithAlpha((byte)Math.Round(245f * vis));
		canvas.DrawCircle(travelerPt, 4.2f, _mapBeaconPaint);
		_mapBeaconPaint.Color = SKColor.Parse("#2F6BFF").WithAlpha((byte)Math.Round(255f * vis));
		canvas.DrawCircle(travelerPt, 2.7f, _mapBeaconPaint);

		_mapPinPaint.Color = SKColor.Parse("#E5483B").WithAlpha((byte)Math.Round(250f * vis));
		canvas.DrawCircle(endPt, 4.8f, _mapPinPaint);
		_mapBeaconPaint.Color = SKColors.White.WithAlpha((byte)Math.Round(245f * vis));
		canvas.DrawCircle(endPt, 1.8f, _mapBeaconPaint);

		if (mapH > 26f)
		{
			_mapSubPaint.Color = new SKColor(225, 232, 242, (byte)Math.Round(195f * vis));
			RendererHelpers.DrawText(canvas, "Shared a location", mapRect.Left + 10f, mapRect.Bottom - 8f, subFont, _mapSubPaint);
			string eta = travelT >= 0.96f ? "Arrived" : travelT >= 0.55f ? "1 min" : "2 min";
			float etaW = RendererHelpers.MeasureText(subFont, eta);
			RendererHelpers.DrawText(canvas, eta, mapRect.Right - etaW - 10f, mapRect.Bottom - 8f, subFont, _mapSubPaint);
		}

		canvas.Restore();
	}
}
