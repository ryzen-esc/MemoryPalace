using System.Collections;
using TMPro;
using UnityEngine;

namespace MemoryPalace
{
    // Drives the recall test from a small panel (same style as the topic panel):
    //   idle  -> "Test me"
    //   question -> "Station 3 of 7: what was here?" + answer choices
    //   feedback -> "Right!" / "It was: ..." for a moment, then the next station
    //   done  -> "5 / 7 remembered" + "Try again" / "Show room again"
    // The panel's front faces its -Z axis (toward the player); the object's origin is the
    // board's centre. Place (and tilt) this object in the scene.
    public class RecallPanel : MonoBehaviour
    {
        public RecallTest test;
        public PalaceBuilder builder;
        public Material material;
        public TMP_FontAsset font;
        [Tooltip("Seconds the verdict stays up before the next station.")]
        public float feedbackSeconds = 1.6f;

        [Header("Layout (metres)")]
        public Vector2 buttonSize = new Vector2(0.30f, 0.055f);
        public float buttonGap = 0.012f;
        public float buttonDepth = 0.025f;
        [Tooltip("Space above the buttons for the header and the prompt.")]
        public float headerHeight = 0.12f;
        public float margin = 0.02f;
        public float buttonFontSize = 0.24f;

        const int Slots = 3;
        readonly PanelButton[] _buttons = new PanelButton[Slots];
        TextMeshPro _header, _prompt;
        Coroutine _feedback;
        enum Mode { Idle, Question, Feedback, Done }
        Mode _mode;
        string[] _choices = new string[0];

        void Start()
        {
            if (test == null || builder == null) { Debug.LogWarning("[MemoryPalace] RecallPanel needs a RecallTest and a PalaceBuilder."); return; }
            float columnHeight = Slots * buttonSize.y + (Slots - 1) * buttonGap;
            float boardH = columnHeight + headerHeight + 2f * margin;
            float top = boardH / 2f - margin, gridTop = top - headerHeight;

            PanelKit.Box("Board", transform, new Vector3(0f, 0f, buttonDepth),
                new Vector3(buttonSize.x + 2f * margin, boardH, 0.01f), PanelKit.BoardColor, material);
            _header = PanelKit.Text("Header", transform, new Vector3(0f, top - 0.022f, 0f), 0.30f, "",
                new Vector2(buttonSize.x, 0.045f), font);
            _prompt = PanelKit.Text("Prompt", transform, new Vector3(0f, gridTop + (headerHeight - 0.045f) / 2f, 0f), 0.22f, "",
                new Vector2(buttonSize.x, headerHeight - 0.05f), font);

            for (int i = 0; i < Slots; i++)
            {
                int slot = i;
                float y = gridTop - buttonSize.y / 2f - i * (buttonSize.y + buttonGap);
                _buttons[i] = PanelButton.Create("Choice " + (i + 1), transform, new Vector3(0f, y, 0f),
                    buttonSize, buttonDepth, "", buttonFontSize, material, font);
                _buttons[i].Pressed += () => OnPressed(slot);
            }

            test.StationStarted += ShowQuestion;
            test.Finished += ShowDone;
            builder.Built += _ => { test.Cancel(); ShowIdle(); }; // a new room ends any running test
            ShowIdle();
        }

        void OnPressed(int slot)
        {
            switch (_mode)
            {
                case Mode.Idle:
                    if (slot == 0) test.Begin();
                    break;
                case Mode.Question:
                    if (slot < _choices.Length) Answer(_choices[slot]);
                    break;
                case Mode.Done:
                    if (slot == 0) test.Begin();                    // Try again
                    else if (slot == 1) { test.ResetRoom(); ShowIdle(); } // Show room again
                    break;
            }
        }

        void Answer(string choice)
        {
            var station = test.Current;
            if (station == null) return;
            bool correct = test.SubmitChoice(choice);
            Debug.Log($"[MemoryPalace] Recall station {station.Idea.order}: picked '{choice}' -> {(correct ? "right" : "wrong")} ({test.Score}/{test.Answered})");
            _mode = Mode.Feedback;
            _prompt.text = correct ? "Right!" : $"It was: {station.Idea.title}";
            for (int i = 0; i < Slots; i++) _buttons[i].SetEnabled(false);
            if (_feedback != null) StopCoroutine(_feedback);
            _feedback = StartCoroutine(NextAfterFeedback());
        }

        IEnumerator NextAfterFeedback()
        {
            yield return new WaitForSeconds(feedbackSeconds);
            _feedback = null;
            if (_mode == Mode.Feedback) test.Advance(); // -> ShowQuestion or ShowDone
        }

        void ShowIdle()
        {
            StopFeedback();
            _mode = Mode.Idle;
            _header.text = "Memory test";
            _prompt.text = "Walk the route, then test yourself.";
            SetButtons(new[] { "Test me" }, PanelKit.AccentColor);
        }

        void ShowQuestion(PalaceStation station)
        {
            StopFeedback();
            _mode = Mode.Question;
            _choices = test.ChoicesFor(station);
            _header.text = $"Station {station.Idea.order} of {test.Total}";
            _prompt.text = "Which idea was here?";
            SetButtons(_choices, PanelKit.IdleColor);
            Debug.Log($"[MemoryPalace] Recall station {station.Idea.order}: choices [{string.Join(" | ", _choices)}]");
        }

        void ShowDone(int score, int total)
        {
            StopFeedback();
            _mode = Mode.Done;
            _header.text = "Test complete";
            _prompt.text = $"{score} / {total} remembered";
            SetButtons(new[] { "Try again", "Show room again" }, PanelKit.AccentColor);
            Debug.Log($"[MemoryPalace] Recall finished: {score} / {total}");
        }

        void SetButtons(string[] labels, Color color)
        {
            for (int i = 0; i < Slots; i++)
            {
                bool used = i < labels.Length;
                _buttons[i].gameObject.SetActive(used);
                if (!used) continue;
                _buttons[i].SetLabel(labels[i]);
                _buttons[i].SetIdleColor(color);
                _buttons[i].SetEnabled(true);
            }
        }

        void StopFeedback()
        {
            if (_feedback != null) { StopCoroutine(_feedback); _feedback = null; }
        }
    }
}
