using System.Diagnostics;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Workbench.Telemetry;

namespace HeadlessTextBox.Workbench.Scenarios;

public sealed class ScenarioRunner
{
    private readonly TelemetryTracker _telemetry;

    public ScenarioRunner(TelemetryTracker telemetry)
    {
        _telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
    }

    public async Task RunResizeStressAsync(TextBox box, Action onStep)
    {
        var originalWidth = box.Width;
        var originalHeight = box.Height;

        for (var w = originalWidth; w >= 160f; w -= 15f)
        {
            _telemetry.Measure($"Stress: Resize ({w:F0}px)", () => box.ChangeSize(w, originalHeight));
            onStep();
            await Task.Delay(16);
        }

        for (var w = 160f; w <= originalWidth; w += 15f)
        {
            _telemetry.Measure($"Stress: Resize ({w:F0}px)", () => box.ChangeSize(w, originalHeight));
            onStep();
            await Task.Delay(16);
        }

        _telemetry.Measure($"Stress: Reset Size", () => box.ChangeSize(originalWidth, originalHeight));
        onStep();
    }

    public async Task RunTypingStressAsync(TextBox box, string sampleText, IFormat fallbackFormat, Action onStep)
    {
        foreach (var c in sampleText)
        {
            _telemetry.Measure($"Stress: Type '{c}'", () => box.Buffer.InsertInherit(c, fallbackFormat));
            onStep();
            await Task.Delay(8);
        }
    }

    public async Task RunUndoRedoStressAsync(TextBox box, int count, Action onStep)
    {
        for (var i = 0; i < count; i++)
        {
            _telemetry.Measure("Stress: Undo", () => box.Buffer.Undo());
            onStep();
            await Task.Delay(12);
        }

        for (var i = 0; i < count; i++)
        {
            _telemetry.Measure("Stress: Redo", () => box.Buffer.Redo());
            onStep();
            await Task.Delay(12);
        }
    }
}
