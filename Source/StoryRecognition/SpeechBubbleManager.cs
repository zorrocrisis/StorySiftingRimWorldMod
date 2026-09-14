using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace StoryRecognition
{
    public class SpeechBubbleManager : GameComponent
    {
        private class ActiveBubble
        {
            public Pawn Pawn;
            public string Text;
            public int ExpireTick;
        }

        private List<ActiveBubble> bubbles = new List<ActiveBubble>();

        public SpeechBubbleManager(Game game) { }

        public void ShowBubble(Pawn pawn, string text, int durationTicks = 180)
        {
            bubbles.RemoveAll(b => b.Pawn == pawn); // one bubble per pawn at a time
            bubbles.Add(new ActiveBubble
            {
                Pawn = pawn,
                Text = text,
                ExpireTick = Find.TickManager.TicksGame + durationTicks
            });
        }

        public override void GameComponentOnGUI()
        {
            bubbles.RemoveAll(b => Find.TickManager.TicksGame > b.ExpireTick
                                 || b.Pawn == null || b.Pawn.Destroyed || !b.Pawn.Spawned);

            foreach (var b in bubbles)
            {
                if (!MainEventLogGatherer.IsOnScreen(b.Pawn.Position)) continue;

                Vector3 worldPos = b.Pawn.DrawPos + new Vector3(0, 0, 0.6f);
                Vector3 screen = Find.Camera.WorldToScreenPoint(worldPos);
                screen.y = UI.screenHeight - screen.y;

                Vector2 size = Text.CalcSize(b.Text);
                size.x = Mathf.Min(size.x + 12f, 1000f);
                Rect rect = new Rect(screen.x - size.x / 2f, screen.y - size.y - 8f, size.x, size.y + 10f);

                GUI.color = new Color(0.08f, 0.08f, 0.08f, 0.85f);
                Widgets.DrawBoxSolid(rect, GUI.color);
                GUI.color = Color.white;
                Widgets.Label(rect.ContractedBy(4f), b.Text);
            }
        }
    }
}
