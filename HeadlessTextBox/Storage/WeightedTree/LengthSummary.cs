namespace HeadlessTextBox.Storage.WeightedTree;

public readonly struct LengthSummary : IWeighted
{
    public int Length { get; }

    public LengthSummary(int length)
    {
        Length = length;
    }
}
