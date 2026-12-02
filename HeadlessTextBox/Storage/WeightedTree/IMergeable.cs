namespace HeadlessTextBox.Storage.WeightedTree;

public interface IMergeable<TSelf> : IBranch<TSelf> where TSelf : IMergeable<TSelf>
{
    bool TryMerge(TSelf right, out TSelf merged);
}
