namespace HeadlessTextBox.Storage.WeightedTree;

public interface IBranch<TSelf> : IWeighted where TSelf : IBranch<TSelf>
{
    (TSelf, TSelf) Split(int index);
}
