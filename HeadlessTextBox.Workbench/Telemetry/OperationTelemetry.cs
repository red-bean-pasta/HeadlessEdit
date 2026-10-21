namespace HeadlessTextBox.Workbench.Telemetry;

public readonly record struct OperationTelemetry(
    string OperationName,
    double DurationMicroseconds,
    long AllocatedBytes,
    DateTime Timestamp
);
