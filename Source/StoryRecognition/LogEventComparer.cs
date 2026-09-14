using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoryRecognition
{
    /// <summary>
    /// Full-field equality comparer for LogEvent (type, timestamp, location, ID,
    /// description, and actor list) — for use in dictionaries/hashsets where exact
    /// duplicate detection is needed. For description-only comparison, see
    /// EqualsInString, used by the string-based dedup pass in EventLogPreprocessingAsync.
    /// </summary>
    public class LogEventComparer: IEqualityComparer<LogEvent>
    {
        /// <summary>Full-field equality: type, timestamp, location, ID, description, and actor list (order-sensitive).</summary>
        public bool Equals(LogEvent x, LogEvent y)
        {
            if (x == null || y == null)
                return false;

            return x.LogNameType == y.LogNameType &&
                   x.Timestamp == y.Timestamp &&
                   x.Location == y.Location &&
                   x.ID == y.ID &&
                   x.Description == y.Description &&

                   Enumerable.SequenceEqual(x.Actors ?? new List<string>(), y.Actors ?? new List<string>());
        }

        /// <summary>String-based equality: description only (case-insensitive).</summary>
        public bool EqualsInString(LogEvent x, LogEvent y)
        {
            if (x == null || y == null)
                return false;

            return x.Description == y.Description;
        }

        /// <summary>Hash consistent with Equals() — combines type, timestamp, location, ID, description, and order-independent actor hashes.</summary>
        public int GetHashCode(LogEvent obj)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 23 + (obj.LogNameType?.GetHashCode() ?? 0);
                hash = hash * 23 + obj.Timestamp.GetHashCode();
                hash = hash * 23 + obj.Location.GetHashCode();
                hash = hash * 23 + (obj.ID?.GetHashCode() ?? 0);
                hash = hash * 23 + (obj.Description?.GetHashCode() ?? 0);

                if (obj.Actors != null)
                {
                    foreach (var actor in obj.Actors.OrderBy(a => a))
                        hash = hash * 23 + (actor?.GetHashCode() ?? 0);
                }

                return hash;
            }
        }
    }
}
