using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>The HELP tab of the MISC window: the first things to try, each with the key bound now, ticked off once done.</summary>
internal sealed class HelpMiscTab : IMiscTab
{
    private const int MaxSteps = 10;

    private readonly KeyHints hints;
    private readonly List<FirstStep> steps = new List<FirstStep>(MaxSteps);

    public HelpMiscTab(KeyHints hints) => this.hints = hints;

    public int Count => 1;
    public AvIcon Icon(int tab) => AvIcon.QuestionMark;
    public string Label(int tab) => MfdStrings.Shell.HelpTabLabel;
    public string Title(int tab) => MfdStrings.Shell.HelpTabLabel;
    public string Help(int tab) => MfdStrings.Tips.HelpTab;

    public void Build(int tab, int page, AvFlow flow, AvConsole console)
    {
        AvSection head = flow.Section(AvIcon.QuestionMark, MfdStrings.Shell.HelpFirstSteps);
        var rows = new AvRow[MaxSteps];
        for (int i = 0; i < MaxSteps; i++) rows[i] = flow.Add(new AvRow(flow.Content));
        AvControl toggle = flow.Buttons(new AvControl.Spec(MfdStrings.Shell.HelpKeyHintsButton, () => hints.Mode = (KeyHintMode)(((int)hints.Mode + 1) % 3))).Controls[0];
        AvTip.Set(toggle.Rect, MfdStrings.Tips.KeyHints);

        void Paint()
        {
            hints.Steps(steps);
            int finished = 0;
            for (int i = 0; i < MaxSteps; i++)
            {
                bool used = i < steps.Count;
                rows[i].SetShown(used);
                if (!used) continue;
                FirstStep s = steps[i];
                bool ok = hints.IsDone(s.Bit);
                if (ok) finished++;
                rows[i].Set((s.Key != null ? "[" + s.Key + "]  " : "") + s.Do, "", ok ? MfdStrings.Shell.HelpDone : MfdStrings.Shell.HelpTodo,
                    ok ? AvState.Ready : AvState.Info);
            }
            head.SetCaption(MfdStrings.Shell.HelpStepsDone(finished, steps.Count));
            toggle.Label = MfdStrings.Shell.HelpKeyHintsMode(hints.Mode.ToString().ToUpperInvariant());
        }

        console.Ticker.Add(page, AvTickRate.Slow, Paint);
        Paint();
    }
}
