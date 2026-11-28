using Avalonia.Controls;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Workbench.Adapters;
using HeadlessTextBox.Workbench.Canvas;
using HeadlessTextBox.Workbench.Scenarios;
using HeadlessTextBox.Workbench.Telemetry;
using HeadlessTextBox.Workbench.ViewModels;

namespace HeadlessTextBox.Workbench.Views;

public partial class MainWindow : Window
{
    private const string InitialText =
        "HeadlessTextBox Engine\n\n" +
        "This is an interactive testbed for HeadlessTextBox. " +
        "You can drag the top header bar to move the text box around the canvas. " +
        "Drag any of the 8 border handles to resize width and height in real time, triggering line re-wrapping. " +
        "Click anywhere inside to position the caret, type new text, backspace, delete, or use mouse wheel to scroll!";

    private readonly WorkbenchViewModel _viewModel = new();
    private readonly TelemetryTracker _telemetry = new();
    private readonly ScenarioRunner _scenarios;
    private SkiaFontFormat? _fontFormat;
    private TextBoxCanvas? _canvas;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;

        _scenarios = new ScenarioRunner(_telemetry);
        _telemetry.TelemetryRecorded += OnTelemetryRecorded;

        InitializeWorkbench();
    }

    private void InitializeWorkbench()
    {
        var fontPath = Path.Combine(AppContext.BaseDirectory, "Assets", "LiberationSans-Regular.ttf");
        _fontFormat = new SkiaFontFormat(fontPath, 16);

        var formatTree = new FormatTree(new FormatPiece(_fontFormat, InitialText.Length), null, null);
        var textBox = new TextBox(
            x: 60f,
            y: 80f,
            width: 440f,
            height: 280f,
            text: InitialText,
            format: formatTree);

        _canvas = new TextBoxCanvas(textBox, _fontFormat, _telemetry);
        CanvasContainer.Children.Add(_canvas);

        _viewModel.UpdateBoxStats(textBox);

        BindScenarioButtons(textBox, _fontFormat);
    }

    private void BindScenarioButtons(TextBox box, IFormat fallbackFormat)
    {
        ResizeStressBtn.Click += async (_, _) =>
        {
            ResizeStressBtn.IsEnabled = false;
            try
            {
                await _scenarios.RunResizeStressAsync(box, () =>
                {
                    _canvas?.InvalidateVisual();
                    _viewModel.UpdateBoxStats(box);
                });
            }
            finally
            {
                ResizeStressBtn.IsEnabled = true;
            }
        };

        TypingStressBtn.Click += async (_, _) =>
        {
            TypingStressBtn.IsEnabled = false;
            try
            {
                const string sample = " [Typing stress test automated injection...]";
                await _scenarios.RunTypingStressAsync(box, sample, fallbackFormat, () =>
                {
                    _canvas?.InvalidateVisual();
                    _viewModel.UpdateBoxStats(box);
                });
            }
            finally
            {
                TypingStressBtn.IsEnabled = true;
            }
        };

        UndoRedoStressBtn.Click += async (_, _) =>
        {
            UndoRedoStressBtn.IsEnabled = false;
            try
            {
                await _scenarios.RunUndoRedoStressAsync(box, 15, () =>
                {
                    _canvas?.InvalidateVisual();
                    _viewModel.UpdateBoxStats(box);
                });
            }
            finally
            {
                UndoRedoStressBtn.IsEnabled = true;
            }
        };
    }

    private void OnTelemetryRecorded(OperationTelemetry telemetry)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _viewModel.RecordTelemetry(telemetry);
            if (_canvas is not null)
                _viewModel.UpdateBoxStats(_canvas.Box);
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _telemetry.TelemetryRecorded -= OnTelemetryRecorded;
        _canvas?.Dispose();
        _fontFormat?.Dispose();
    }
}
