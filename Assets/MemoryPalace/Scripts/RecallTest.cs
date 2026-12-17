using System.Text;
using UnityEngine;

namespace MemoryPalace
{
    // The payoff beat: hide every object, the learner names what stood at each
    // station, and the plinth lights green (right) or red (wrong).
    public class RecallTest : MonoBehaviour
    {
        public PalaceBuilder builder;
        public bool Running { get; private set; }
        public int Score { get; private set; }
        public int Answered { get; private set; }
        public event System.Action<PalaceStation, bool> StationAnswered;
        public event System.Action<int, int> Finished;

        public void Begin()
        {
            Score = Answered = 0;
            Running = true;
            foreach (var s in builder.Stations) { s.ResetVisual(); s.SetHidden(true); }
        }

        // Called by the UI or by speech-to-text with what the learner said for a station.
        public bool Submit(PalaceStation station, string spoken)
        {
            if (!Running || station == null || station.Recalled) return false;
            bool correct = Matches(spoken, station.Idea.recall?.answers);
            station.MarkRecalled(correct);
            Answered++;
            if (correct) Score++;
            StationAnswered?.Invoke(station, correct);
            if (Answered >= builder.Stations.Count)
            {
                Running = false;
                Finished?.Invoke(Score, builder.Stations.Count);
            }
            return correct;
        }

        public void RevealAll()
        {
            Running = false;
            foreach (var s in builder.Stations) s.SetHidden(false);
        }

        // Lenient match: normalise case/punctuation, accept if any expected phrase
        // appears in what was said, or what was said appears in a phrase (for short
        // answers like "dominoes" vs "falling dominoes").
        public static bool Matches(string spoken, string[] answers)
        {
            if (string.IsNullOrWhiteSpace(spoken) || answers == null) return false;
            string said = Normalise(spoken);
            foreach (var a in answers)
            {
                string expected = Normalise(a);
                if (expected.Length == 0) continue;
                if (said.Contains(expected)) return true;
                if (said.Length >= 4 && expected.Contains(said)) return true;
            }
            return false;
        }

        static string Normalise(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) { sb.Append(c); space = false; }
                else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
            }
            return sb.ToString().Trim();
        }
    }
}
