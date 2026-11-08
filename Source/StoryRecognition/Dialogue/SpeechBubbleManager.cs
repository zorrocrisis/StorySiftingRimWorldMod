using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace StoryRecognition
{
    /// <summary>
    /// Draws word-wrapped speech bubbles above pawns: fade in/out tied to game time
    /// (pausing freezes them), semi-transparent on mouse hover, click-through, one line
    /// per pawn at a time (extra lines queue behind), and no overlap between bubbles.
    // Stays in the root namespace on purpose: RimWorld saves GameComponents by full
    // class name, so moving it would make older saves log a "Could not find class" error.
    public class SpeechBubbleManager : GameComponent
    {
        /// </summary>
        /// <summary>Master switch; wire this to a mod setting or toggle later.</summary>
        public static bool Enabled = true;

        // --- Tuning ---
        private const float MaxTextWidth = 200f;
        private const float Padding = 6f;
        private const float TailSize = 10f;       // diamond size; ~70% of it sticks out
        private const float WorldOffsetZ = 0.9f;  // how far above the pawn the tail points
        private const float HoverAlpha = 0.15f;
        private const int FadeInTicks = 12;
        private const int FadeOutTicks = 30;
        private const int GapTicks = 10;          // pause between consecutive lines of one pawn

        private class Bubble
        {
            public Pawn Pawn;
            public string Speaker;
            public string Text;
            public Color Color;   // per-pawn accent color, set once at creation
            public int StartTick;
            public int HoldTicks;

            // Measured lazily on first draw (Text.CalcSize needs a GUI context)
            public bool Measured;
            public Vector2 Size;
            public float NameHeight;
            public float TextHeight;

            public int EndTick => StartTick + FadeInTicks + HoldTicks + FadeOutTicks;
        }


        // Required constructor: RimWorld instantiates every GameComponent subclass automatically.
        public SpeechBubbleManager(Game game) { }

        private readonly List<Bubble> bubbles = new List<Bubble>();
        private readonly List<Rect> drawnRects = new List<Rect>(); // reused every frame


        // Reading time: ~4 ticks per character plus a base (2 seconds), so long lines stay up longer.
        private static int HoldFor(string text) => 120 + text.Length * 4;

        /// <summary>
        /// Stable per-pawn color: hue comes from the pawn's unique thingIDNumber, spread by the
        /// golden ratio so consecutive IDs land far apart on the color wheel. Saturation and
        /// value are fixed so every color stays readable on the dark bubble background.
        /// </summary>
        private static Color ColorFor(Pawn pawn)
        {
            float hue = (pawn.thingIDNumber * 0.61803398875f) % 1f;
            return Color.HSVToRGB(hue, 0.55f, 1f);
        }

        /// <summary>
        /// Queues a bubble for pawn. If the pawn is already talking, it starts after
        /// their current/queued lines finish. delayTicks offsets the start (for conversations).
        /// </summary>
        /// 
        public void ShowBubble(Pawn pawn, string text, int delayTicks = 0)
        {
            if (!Enabled || pawn == null || string.IsNullOrWhiteSpace(text)) return;

            int start = Find.TickManager.TicksGame + delayTicks;
            foreach (Bubble existing in bubbles)
            {
                if (existing.Pawn == pawn)
                    start = Mathf.Max(start, existing.EndTick + GapTicks);
            }

            bubbles.Add(new Bubble
            {
                Pawn = pawn,
                Speaker = pawn.LabelShort,
                Text = text,
                Color = ColorFor(pawn),
                StartTick = start,
                HoldTicks = HoldFor(text)
            });
        }

        /// <summary>Plays lines back to back, each starting after the previous one has been read.</summary>
        public void ShowConversation(IList<KeyValuePair<Pawn, string>> lines)
        {
            int delay = 0;
            foreach (var line in lines)
            {
                ShowBubble(line.Key, line.Value, delay);
                delay += FadeInTicks + HoldFor(line.Value) + 20;
            }
        }

        public override void GameComponentTick()
        {
            // Cleanup only; drawing happens in GameComponentOnGUI.
            int now = Find.TickManager.TicksGame;
            for (int i = bubbles.Count - 1; i >= 0; i--)
            {
                Bubble b = bubbles[i];
                if (now > b.EndTick || b.Pawn == null || b.Pawn.Destroyed)
                    bubbles.RemoveAt(i);
            }
        }

        public override void GameComponentOnGUI()
        {
            // OnGUI fires several times per frame (Layout, MouseMove, ...); draw once.
            if (Event.current.type != EventType.Repaint || bubbles.Count == 0) return;
            if (Find.CurrentMap == null || Find.CameraDriver.CurrentZoom >= CameraZoomRange.Far) return;

            int now = Find.TickManager.TicksGame;
            Rect screen = new Rect(0f, 0f, UI.screenWidth, UI.screenHeight);

            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            bool oldWrap = Text.WordWrap;
            Text.Anchor = TextAnchor.UpperLeft;

            drawnRects.Clear();

            foreach (Bubble b in bubbles)
            {
                if (now < b.StartTick) continue;

                Pawn p = b.Pawn;
                if (p == null || !p.Spawned || p.Map != Find.CurrentMap) continue;

                float alpha = ComputeAlpha(b, now);
                if (alpha <= 0f) continue;

                if (!b.Measured) Measure(b);

                // Vanilla helper: handles camera projection, UI scale and y-flip.
                Vector2 anchor = GenMapUI.LabelDrawPosFor(p, WorldOffsetZ);
                Rect rect = new Rect(anchor.x - b.Size.x / 2f, anchor.y - b.Size.y - TailSize * 0.7f,
                                        b.Size.x, b.Size.y);

                if (!rect.Overlaps(screen)) continue;

                // Push up past any bubble already drawn this frame.
                bool moved = false;
                for (int pass = 0; pass < 6; pass++)
                {
                    bool hit = false;
                    for (int i = 0; i < drawnRects.Count; i++)
                    {
                        if (rect.Overlaps(drawnRects[i]))
                        {
                            rect.y = drawnRects[i].y - rect.height - 3f;
                            hit = moved = true;
                        }
                    }
                    if (!hit) break;
                }
                drawnRects.Add(rect);

                // Hover = nearly transparent. We only draw (no buttons), so clicks pass through.
                if (Mouse.IsOver(rect)) alpha *= HoverAlpha;

                DrawBubble(rect, anchor.x, drawTail: !moved, b, alpha);
            }

            GUI.color = Color.white;
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }

        private static float ComputeAlpha(Bubble b, int now)
        {
            int t = now - b.StartTick;
            if (t < FadeInTicks) return t / (float)FadeInTicks;
            t -= FadeInTicks;
            if (t < b.HoldTicks) return 1f;
            t -= b.HoldTicks;
            return Mathf.Clamp01(1f - t / (float)FadeOutTicks);
        }

        private static void Measure(Bubble b)
        {
            Text.Font = GameFont.Tiny;
            b.NameHeight = Text.LineHeight;
            float nameWidth = Text.CalcSize(b.Speaker).x;

            Text.Font = GameFont.Small;
            Text.WordWrap = false;
            float natural = Text.CalcSize(b.Text).x;
            float textWidth = Mathf.Min(Mathf.Max(natural, nameWidth), MaxTextWidth) + 2f;

            Text.WordWrap = true;
            b.TextHeight = Text.CalcHeight(b.Text, textWidth);

            b.Size = new Vector2(textWidth + Padding * 2f, b.NameHeight + b.TextHeight + Padding * 2f);
            b.Measured = true;
        }

        private static void DrawBubble(Rect rect, float tailX, bool drawTail, Bubble b, float alpha)
        {
            Color fill = new Color(0.10f, 0.10f, 0.12f, 0.88f * alpha);
            Color outline = Color.Lerp(new Color(0.45f, 0.45f, 0.50f), b.Color, 0.6f);
            outline.a = alpha;

            // Tail = rotated square: outline diamond under the box, fill diamond over it
            // so the join with the bottom edge is seamless.
            Vector2 tailCenter = new Vector2(Mathf.Clamp(tailX, rect.x + 10f, rect.xMax - 10f), rect.yMax);
            if (drawTail) DrawDiamond(tailCenter, TailSize, outline);
            Widgets.DrawBoxSolidWithOutline(rect, fill, outline);
            if (drawTail) DrawDiamond(tailCenter, TailSize - 2f, fill);

            float innerWidth = rect.width - Padding * 2f;
            float y = rect.y + Padding;

            Text.Font = GameFont.Tiny;
            GUI.color = new Color(b.Color.r, b.Color.g, b.Color.b, alpha);
            Widgets.Label(new Rect(rect.x + Padding, y, innerWidth, b.NameHeight), b.Speaker);
            y += b.NameHeight;

            Text.Font = GameFont.Small;
            Text.WordWrap = true;
            Color body = Color.Lerp(b.Color, Color.white, 0.65f);
            GUI.color = new Color(body.r, body.g, body.b, alpha);
            Widgets.Label(new Rect(rect.x + Padding, y, innerWidth, b.TextHeight), b.Text);
        }

        private static void DrawDiamond(Vector2 center, float size, Color color)
        {
            Matrix4x4 old = GUI.matrix;
            GUIUtility.RotateAroundPivot(45f, center);
            Widgets.DrawBoxSolid(new Rect(center.x - size / 2f, center.y - size / 2f, size, size), color);
            GUI.matrix = old;
        }


    }
    
}
