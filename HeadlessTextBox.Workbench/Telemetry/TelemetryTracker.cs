using System.Diagnostics;

namespace HeadlessTextBox.Workbench.Telemetry;

public sealed class TelemetryTracker
{
    private static readonly double TimestampToMicroseconds = 1_000_000.0 / Stopwatch.Frequency;

    public event Action<OperationTelemetry>? TelemetryRecorded;

    public void Measure(string operationName, Action action)
    {
        if (action is null)
            throw new ArgumentNullException(nameof(action));

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTimestamp = Stopwatch.GetTimestamp();

        action();

        var endTimestamp = Stopwatch.GetTimestamp();
        var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

        var durationMicros = (endTimestamp - startTimestamp) * TimestampToMicroseconds;
        var allocatedBytes = Math.Max(0, allocatedAfter - allocatedBefore);

        var record = new OperationTelemetry(operationName, durationMicros, allocatedBytes, DateTime.Now);
        TelemetryRecorded?.Invoke(record);
    }

    public T Measure<T>(string operationName, Func<T> func)
    {
        if (func is null)
            throw new ArgumentNullException(nameof(func));

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTimestamp = Stopwatch.GetTimestamp();

        var result = func();

        var endTimestamp = Stopwatch.GetTimestamp();
        var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

        var durationMicros = (endTimestamp - startTimestamp) * TimestampToMicroseconds;
        var allocatedBytes = Math.Max(0, allocatedAfter - allocatedBefore);

        var record = new OperationTelemetry(operationName, durationMicros, allocatedBytes, DateTime.Now);
        TelemetryRecorded?.Invoke(record);

        return result;
    }
}
