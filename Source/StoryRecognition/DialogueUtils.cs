using RimWorld;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace StoryRecognition
{
    public class DialogueRecord : IExposable
    {
        public string EventId;        // ties back to your SL_Timestamp_..._ID tag
        public string EventSummary;   // short text, same shape as your existing log lines
        public string SourcePawnId;   // who told them; null if witnessed directly
        public int TickLearned;
        public string ReportedVersion; // reported speech version
        public string TargetPawnId;   // who the speech was directed to

        public void ExposeData()
        {
            Scribe_Values.Look(ref EventId, "eventId");
            Scribe_Values.Look(ref EventSummary, "eventSummary");
            Scribe_Values.Look(ref SourcePawnId, "sourcePawnId");
            Scribe_Values.Look(ref TickLearned, "tickLearned");
        }
    }

    public static class DialogueHelper
    {
        public static bool AreColonistsBeingLookedAt(Pawn a, Pawn b)
        {
            Camera camera = Find.Camera;

            if (camera == null)
                return false;

            Vector3 aScreen = camera.WorldToScreenPoint(a.DrawPos);
            Vector3 bScreen = camera.WorldToScreenPoint(b.DrawPos);

            if (!IsScreenPointVisible(aScreen) ||
                !IsScreenPointVisible(bScreen))
                return false;

            // The pair's midpoint in screen space.
            Vector2 pairCenter = new Vector2(
                (aScreen.x + bScreen.x) * 0.5f,
                (aScreen.y + bScreen.y) * 0.5f
            );

            Vector2 screenCenter = new Vector2(
                Screen.width * 0.5f,
                Screen.height * 0.5f
            );

            // How far from the center the pair can be.
            const float focusRadius = 450f;

            return Vector2.Distance(pairCenter, screenCenter) <= focusRadius;
        }

        private static bool IsScreenPointVisible(Vector3 screenPos)
        {
            return screenPos.z > 0f &&
                   screenPos.x >= 0f &&
                   screenPos.x <= Screen.width &&
                   screenPos.y >= 0f &&
                   screenPos.y <= Screen.height;
        }


    }
}
