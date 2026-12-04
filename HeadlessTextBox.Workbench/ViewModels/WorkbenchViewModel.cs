using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using HeadlessTextBox.Workbench.Telemetry;

namespace HeadlessTextBox.Workbench.ViewModels;

public sealed class WorkbenchViewModel : INotifyPropertyChanged
{
    private string _lastOperation = "Ready";
    private double _lastDurationMicros = 0;
    private long _lastAllocatedBytes = 0;
    private float _boxX;
    private float _boxY;
    private float _boxWidth;
    private float _boxHeight;
    private float _scrolled;
    private float _bufferHeight;

    public string LastOperation
    {
        get => _lastOperation;
        set => SetField(ref _lastOperation, value);
    }

    public double LastDurationMicros
    {
        get => _lastDurationMicros;
        set => SetField(ref _lastDurationMicros, value);
    }

    public long LastAllocatedBytes
    {
        get => _lastAllocatedBytes;
        set => SetField(ref _lastAllocatedBytes, value);
    }

    public float BoxX
    {
        get => _boxX;
        set => SetField(ref _boxX, value);
    }

    public float BoxY
    {
        get => _boxY;
        set => SetField(ref _boxY, value);
    }

    public float BoxWidth
    {
        get => _boxWidth;
        set => SetField(ref _boxWidth, value);
    }

    public float BoxHeight
    {
        get => _boxHeight;
        set => SetField(ref _boxHeight, value);
    }

    public float Scrolled
    {
        get => _scrolled;
        set => SetField(ref _scrolled, value);
    }

    public float BufferHeight
    {
        get => _bufferHeight;
        set => SetField(ref _bufferHeight, value);
    }

    public ObservableCollection<string> OperationLogs { get; } = new();

    public void RecordTelemetry(OperationTelemetry telemetry)
    {
        LastOperation = telemetry.OperationName;
        LastDurationMicros = telemetry.DurationMicroseconds;
        LastAllocatedBytes = telemetry.AllocatedBytes;

        var logEntry = $"[{telemetry.Timestamp:HH:mm:ss.fff}] {telemetry.OperationName}: {telemetry.DurationMicroseconds:F1} µs, {telemetry.AllocatedBytes} B";
        OperationLogs.Insert(0, logEntry);

        while (OperationLogs.Count > 25)
            OperationLogs.RemoveAt(OperationLogs.Count - 1);
    }

    public void UpdateBoxStats(TextBox box)
    {
        BoxX = box.X;
        BoxY = box.Y;
        BoxWidth = box.Width;
        BoxHeight = box.Height;
        Scrolled = box.Scrolled;
        BufferHeight = box.ContentHeight;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
