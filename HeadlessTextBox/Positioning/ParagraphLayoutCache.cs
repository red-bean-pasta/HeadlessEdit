using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning;

/// <summary>Retains paragraph layouts in order of use and clears them when they leave the cache.</summary>
/// <remarks>Retain paragraphs after laying them out. Invalidated layouts occupy their slots until reused or released.</remarks>
public class ParagraphLayoutCache
{
    private readonly int _capacity;
    private readonly LinkedList<Paragraph> _recency = new();
    private readonly Dictionary<Paragraph, LinkedListNode<Paragraph>> _nodes =
        new(ReferenceEqualityComparer.Instance);

    public ParagraphLayoutCache(int capacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _capacity = capacity;
    }

    public void Retain(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        AssertException.ThrowIf(!paragraph.HasLayout, "A cached paragraph must have layout.");
        if (_nodes.TryGetValue(paragraph, out var existing))
        {
            if (existing != _recency.Last)
            {
                _recency.Remove(existing);
                _recency.AddLast(existing);
            }
            return;
        }

        if (_nodes.Count < _capacity)
        {
            _nodes.Add(paragraph, _recency.AddLast(paragraph));
            return;
        }

        // Reuse the oldest node so walking beyond capacity adds no cache allocation.
        var oldest = _recency.First ?? throw new InvalidOperationException("A full cache must have an oldest paragraph.");
        if (!_nodes.Remove(oldest.Value))
            throw new InvalidOperationException("The oldest paragraph is missing from the cache lookup.");

        _recency.RemoveFirst();
        oldest.Value.ClearLayout();
        oldest.Value = paragraph;
        _recency.AddLast(oldest);
        _nodes.Add(paragraph, oldest);
    }

    public void Forget(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        var found = _nodes.TryGetValue(paragraph, out var node);
        AssertException.ThrowIf(!found && paragraph.HasLayout, "The paragraph layout and cache are out of sync.");
        if (!found)
            return;

        _nodes.Remove(paragraph);
        _recency.Remove(node!);
        paragraph.ClearLayout();
    }

    public void Clear()
    {
        foreach (var paragraph in _recency)
            paragraph.ClearLayout();

        _recency.Clear();
        _nodes.Clear();
    }
}
