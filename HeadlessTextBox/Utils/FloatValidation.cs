namespace HeadlessTextBox.Utils;

internal static class FloatValidation
{
    public static void ThrowIfNotFinite(float value, string paramName)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(paramName, "Value must be finite.");
    }

    public static void ThrowIfNegativeOrNotFinite(float value, string paramName)
    {
        if (!float.IsFinite(value) || value < 0f)
            throw new ArgumentOutOfRangeException(paramName, "Value must be finite and non-negative.");
    }
}
