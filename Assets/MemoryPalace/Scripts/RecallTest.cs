using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MemoryPalace
{
    // The payoff beat: every object vanishes, then the learner walks the route station by
    // station (1 -> N) and says or picks what stood there; the plinth lights green (right) or
    // red (wrong) and the object comes back as the reveal.
    public class RecallTest : MonoBehaviour
    {
        public PalaceBuilder builder;
        [Tooltip("Answer choices shown per station (the right one plus distractors from the same palace).")]
        public int choiceCount = 3;

        public bool Running { get; private set; }
        public int Score { get; private set; }
        public int Answered { get; private set; }
        public int Total => builder ? builder.Stations.Count : 0;
        public int CurrentIndex { get; private set; } = -1;
        public PalaceStation Current =>
            Running && CurrentIndex >= 0 && CurrentIndex < Total ? builder.Stations[CurrentIndex] : null;
        // True after the current station was answered, until Advance().
        public bool CurrentAnswered { get; private set; }

        public event Action Began;
        public event Action<PalaceStation> StationStarted;
        public event Action<PalaceStation, bool> StationAnswered;
        public event Action<int, int> Finished;

        public void Begin()
        {
            if (Total == 0) return;
            Score = Answered = 0;
            Running = true;
            Began?.Invoke();
            foreach (var s in builder.Stations) { s.ResetVisual(); s.SetHighlight(false); s.SetHidden(true, animate: true); }
            CurrentIndex = -1;
            Advance();
        }

        // Move to the next station, or finish after the last one.
        public void Advance()
        {
            if (!Running) return;
            if (Current != null) Current.SetHighlight(false);
            CurrentIndex++;
            CurrentAnswered = false;
            if (CurrentIndex >= Total) { Finish(); return; }
            Current.SetHighlight(true);
            StationStarted?.Invoke(Current);
        }

        // Choice answer for the current station. Returns whether it was right.
        public bool SubmitChoice(string chosenTitle)
        {
            var s = Current;
            if (s == null || CurrentAnswered) return false;
            bool correct = string.Equals(chosenTitle, s.Idea.title, StringComparison.Ordinal);
            Record(s, correct);
            return correct;
        }

        // Spoken answer for the current station (for speech-to-text later).
        public bool Submit(string spoken)
        {
            var s = Current;
            if (s == null || CurrentAnswered) return false;
            bool correct = Matches(spoken, s.Idea.recall?.answers) || Matches(spoken, new[] { s.Idea.title });
            Record(s, correct);
            return correct;
        }

        void Record(PalaceStation s, bool correct)
        {
            CurrentAnswered = true;
            s.SetHighlight(false);
            s.MarkRecalled(correct);
            Answered++;
            if (correct) Score++;
            StationAnswered?.Invoke(s, correct);
        }

        void Finish()
        {
            Running = false;
            CurrentIndex = -1;
            Finished?.Invoke(Score, Total);
        }

        // The right title plus distractors drawn from the other stations' titles, shuffled.
        public string[] ChoicesFor(PalaceStation station)
        {
            var others = new List<string>();
            foreach (var s in builder.Stations)
                if (s != station && !string.IsNullOrEmpty(s.Idea.title) && s.Idea.title != station.Idea.title && !others.Contains(s.Idea.title))
                    others.Add(s.Idea.title);
            Shuffle(others);
            var choices = new List<string> { station.Idea.title };
            for (int i = 0; i < others.Count && choices.Count < Mathf.Max(2, choiceCount); i++) choices.Add(others[i]);
            Shuffle(choices);
            return choices.ToArray();
        }

        // Back to the normal room: everything shown, colours and glow cleared.
        public void ResetRoom()
        {
            Running = false;
            CurrentIndex = -1;
            CurrentAnswered = false;
            if (!builder) return;
            foreach (var s in builder.Stations) { s.ResetVisual(); s.SetHighlight(false); s.SetHidden(false, animate: true); }
        }

        // Ends a test without scoring (e.g. when a new room is built).
        public void Cancel()
        {
            Running = false;
            CurrentIndex = -1;
            CurrentAnswered = false;
        }

        public void RevealAll()
        {
            Running = false;
            foreach (var s in builder.Stations) { s.SetHighlight(false); s.SetHidden(false); }
        }

        static void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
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
