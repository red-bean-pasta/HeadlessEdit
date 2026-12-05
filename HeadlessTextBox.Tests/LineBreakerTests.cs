using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.TextSegmentation;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
using Icu;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class LineBreakerTests
{
    private sealed class CloseCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }

    private static readonly ConcurrentDictionary<IntPtr, (CloseCounter Counter, ManualResetEventSlim? Signal)> CloseCallbacks = new();

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnNativeClose(IntPtr nativeHandle)
    {
        if (CloseCallbacks.TryGetValue(nativeHandle, out var entry))
        {
            entry.Counter.Increment();
            entry.Signal?.Set();
        }
    }

    [Fact]
    public void PublicApi_DoesNotExposeLineBreakerDisposalOrManagerLookup()
    {
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(LineBreaker)));
        Assert.Null(typeof(LineBreaker).GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance));
        Assert.Null(typeof(LineBreakerManager).GetMethod("Get", BindingFlags.Public | BindingFlags.Static));
    }

    [Fact]
    public void Validation_FailsLoudlyOnInvalidArgumentsAndDefaultEnumerator()
    {
        Assert.Throws<ArgumentNullException>(() => new LineBreaker(null!));

        var breaker = new LineBreaker(new Locale("en_US"));
        unsafe
        {
            const string sample = "Hello";
            fixed (char* ptr = sample)
            {
                var p = ptr;
                Assert.Throws<ArgumentOutOfRangeException>(() => breaker.Enumerate(p, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    LineBreakerManager.Enumerate(new Locale("en_US"), p, -1));
            }

            Assert.Throws<ArgumentNullException>(() => breaker.Enumerate(null, 1));
            Assert.Throws<ArgumentNullException>(() =>
                LineBreakerManager.Enumerate(new Locale("en_US"), null, 1));
        }

        Assert.Throws<InvalidOperationException>(() =>
        {
            var enumerator = default(BreakEnumerator);
            enumerator.MoveNext();
        });
    }

    [Fact]
    public void Enumerate_EmptyTextAndNullZeroLength_YieldsNoSlices()
    {
        var locale = new Locale("en_US");
        unsafe
        {
            var nullZeroCount = 0;
            foreach (var _ in LineBreakerManager.Enumerate(locale, null, 0))
                nullZeroCount++;
            Assert.Equal(0, nullZeroCount);

            var empty = string.Empty;
            fixed (char* ptr = empty)
            {
                var emptyCount = 0;
                foreach (var _ in LineBreakerManager.Enumerate(locale, ptr, 0))
                    emptyCount++;
                Assert.Equal(0, emptyCount);
            }
        }
    }

    [Fact]
    public void Enumerate_EarlyTermination_DoesNotCorruptSubsequentEnumeration()
    {
        var locale = new Locale("en_US");
        const string firstText = "alpha beta gamma delta";
        const string secondText = "one two three";
        var expectedSecond = CollectBreakSlicesWithManager(locale, secondText);

        unsafe
        {
            fixed (char* firstPtr = firstText)
            {
                foreach (var slice in LineBreakerManager.Enumerate(locale, firstPtr, firstText.Length))
                {
                    Assert.True(slice.Length > 0);
                    break;
                }
            }
        }

        var actualSecond = CollectBreakSlicesWithManager(locale, secondText);
        Assert.Equal(expectedSecond, actualSecond);
    }

    [Fact]
    public void BreakEnumerator_RootsSafeHandleAcrossGc_WhenLineBreakerIsUnreferenced()
    {
        const string text = "First second third fourth fifth sixth seventh eighth";
        var locale = new Locale("en_US");
        var expected = CollectBreakSlicesWithManager(locale, text);
        var actual = new List<Slice>();

        unsafe
        {
            fixed (char* ptr = text)
            {
                var enumerator = StartDetachedEnumeration(
                    locale,
                    ptr,
                    text.Length,
                    out var weakBreaker,
                    out var weakHandle);

                Assert.True(enumerator.MoveNext());
                actual.Add(enumerator.Current);

                ForceFullGc();

                Assert.False(IsAlive(weakBreaker));
                Assert.True(IsAlive(weakHandle));

                while (enumerator.MoveNext())
                    actual.Add(enumerator.Current);
            }
        }

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ThreadLocalCache_ReusesPerThreadAndLocale_AndIsolatesAcrossThreadsAndLocales()
    {
        var enUs1 = LineBreakerManager.GetOrCreateForCurrentThread(new Locale("en_US"));
        var enUs2 = LineBreakerManager.GetOrCreateForCurrentThread(new Locale("en_US"));
        var jaJp = LineBreakerManager.GetOrCreateForCurrentThread(new Locale("ja_JP"));
        var default1 = LineBreakerManager.GetOrCreateForCurrentThread(null);
        var default2 = LineBreakerManager.GetOrCreateForCurrentThread(null);

        Assert.Same(enUs1, enUs2);
        Assert.NotSame(enUs1, jaJp);
        Assert.Same(default1, default2);

        LineBreaker? workerA = null;
        LineBreaker? workerB = null;

        var threadA = new Thread(() =>
            workerA = LineBreakerManager.GetOrCreateForCurrentThread(new Locale("en_US")));
        var threadB = new Thread(() =>
            workerB = LineBreakerManager.GetOrCreateForCurrentThread(new Locale("en_US")));

        threadA.Start();
        threadB.Start();
        threadA.Join();
        threadB.Join();

        Assert.NotNull(workerA);
        Assert.NotNull(workerB);
        Assert.NotSame(enUs1, workerA);
        Assert.NotSame(enUs1, workerB);
        Assert.NotSame(workerA, workerB);
    }

    [Fact]
    public void ConcurrentEnumerate_SameLocaleDifferentTexts_ProducesExactBreakPoints()
    {
        var samples = new[]
        {
            "The quick brown fox jumps over the lazy dog repeatedly without pausing.",
            "Supercalifragilisticexpialidocious-hyphenated-words-and-more-tokens-here!",
            "日本語のテキストとEnglish words mixed together for line breaking.",
            "alpha, beta; gamma: delta! epsilon? zeta... eta/theta+iota=kappa.",
            "Short",
            "   leading and trailing spaces   and   multiple   gaps   inside   ",
            "Line-breaking across 123-456-7890 numbers, URLs https://example.com/a/b/c, and symbols.",
            "A\u0301e\u0301i\u0301o\u0301u\u0301 combining marks followed by normal prose words."
        };

        var baselines = samples
            .Select(text => CollectBreakSlicesWithManager(new Locale("en_US"), text))
            .ToArray();

        const int iterationsPerThread = 200;
        using var startBarrier = new Barrier(samples.Length);
        var failures = new ConcurrentQueue<Exception>();
        var threads = new Thread[samples.Length];

        for (var t = 0; t < samples.Length; t++)
        {
            var threadIndex = t;
            threads[t] = new Thread(() =>
            {
                try
                {
                    var text = samples[threadIndex];
                    var expected = baselines[threadIndex];
                    var locale = new Locale("en_US");

                    startBarrier.SignalAndWait();

                    for (var i = 0; i < iterationsPerThread; i++)
                    {
                        var actual = CollectBreakSlicesWithManager(locale, text);
                        Assert.Equal(expected, actual);
                    }
                }
                catch (Exception ex)
                {
                    failures.Enqueue(ex);
                }
            });
            threads[t].Start();
        }

        foreach (var thread in threads)
            thread.Join();

        Assert.Empty(failures);
    }

    [Fact]
    public void ConcurrentTextBoxLayout_SameLocaleDifferentDocuments_MatchesSingleThreadedBaselines()
    {
        var cases = new (string Text, float Width)[]
        {
            ("Hello world from thread zero with wrapping across multiple lines", 95f),
            ("Supercalifragilistic long-word fallback plus trailing text", 80f),
            ("Paragraph one\n\nParagraph two with\r\nCRLF breaks and wrapping", 110f),
            ("Alpha beta gamma delta epsilon zeta eta theta iota kappa", 75f),
            ("SingleLineFits", 300f),
            ("Narrow-hyphenated-token-sequence-with-spaces and punctuation!", 65f),
            ("   Whitespace   preserved   across   soft   wraps   cleanly   ", 90f),
            ("Unicode combining a\u0301b\u0301c\u0301 and prose wrapping test case", 85f)
        };

        var baselines = cases
            .Select(c => MeasureLayoutBaseline(c.Text, c.Width))
            .ToArray();

        const int iterationsPerThread = 50;
        using var startBarrier = new Barrier(cases.Length);
        var failures = new ConcurrentQueue<Exception>();
        var threads = new Thread[cases.Length];

        for (var t = 0; t < cases.Length; t++)
        {
            var threadIndex = t;
            threads[t] = new Thread(() =>
            {
                try
                {
                    var (text, width) = cases[threadIndex];
                    var (expectedHeight, expectedRects) = baselines[threadIndex];

                    startBarrier.SignalAndWait();

                    for (var i = 0; i < iterationsPerThread; i++)
                    {
                        var (actualHeight, actualRects) = MeasureLayoutBaseline(text, width);
                        Assert.Equal(expectedHeight, actualHeight);
                        Assert.Equal(expectedRects, actualRects);
                    }
                }
                catch (Exception ex)
                {
                    failures.Enqueue(ex);
                }
            });
            threads[t].Start();
        }

        foreach (var thread in threads)
            thread.Join();

        Assert.Empty(failures);
    }

    [Fact]
    public void SafeHandle_ClosesExactlyOnce_SkipsWhenSessionInactive_AndFinalizesWhenUnreachable()
    {
        var (libraryHandle, sessionToken) = IcuHooks.GetActiveSession();
        var activeHandleId = new IntPtr(101);
        var inactiveHandleId = new IntPtr(202);
        var finalizerHandleId = new IntPtr(303);

        var activeCounter = new CloseCounter();
        var inactiveCounter = new CloseCounter();
        var finalizerCounter = new CloseCounter();
        using var closedSignal = new ManualResetEventSlim(false);

        CloseCallbacks[activeHandleId] = (activeCounter, null);
        CloseCallbacks[inactiveHandleId] = (inactiveCounter, null);
        CloseCallbacks[finalizerHandleId] = (finalizerCounter, closedSignal);
        try
        {
            unsafe
            {
                var activeHandle = new IcuBreakIteratorHandle(activeHandleId, &OnNativeClose, libraryHandle, sessionToken);
                activeHandle.Dispose();
                activeHandle.Dispose();
                Assert.Equal(1, activeCounter.Count);

                var inactiveHandle = new IcuBreakIteratorHandle(inactiveHandleId, &OnNativeClose, libraryHandle, new object());
                inactiveHandle.Dispose();
                Assert.Equal(0, inactiveCounter.Count);
            }

            var weakFinalized = AllocateUnreachableHandle(finalizerHandleId, libraryHandle, sessionToken);

            for (var attempt = 0; attempt < 5 && !closedSignal.IsSet; attempt++)
                ForceFullGc();

            Assert.True(closedSignal.Wait(TimeSpan.FromSeconds(5)), "Expected finalizer to release IcuBreakIteratorHandle.");
            Assert.Equal(1, finalizerCounter.Count);
            Assert.False(IsAlive(weakFinalized));
        }
        finally
        {
            CloseCallbacks.TryRemove(activeHandleId, out _);
            CloseCallbacks.TryRemove(inactiveHandleId, out _);
            CloseCallbacks.TryRemove(finalizerHandleId, out _);
        }
    }

    [Fact]
    public void ExitedThread_RealLineBreakerHandle_ReclaimedByGcWithoutCrash()
    {
        var weakHandle = RunOnDedicatedThreadAndReturnWeakHandle();

        for (var attempt = 0; attempt < 10 && IsAlive(weakHandle); attempt++)
            ForceFullGc();

        Assert.False(IsAlive(weakHandle));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<IcuBreakIteratorHandle> RunOnDedicatedThreadAndReturnWeakHandle()
    {
        WeakReference<IcuBreakIteratorHandle>? weakHandle = null;
        var worker = new Thread(() =>
        {
            var locale = new Locale("en_US");
            var slices = CollectBreakSlicesWithManager(locale, "Thread local ICU cleanup test");
            Assert.NotEmpty(slices);

            var breaker = LineBreakerManager.GetOrCreateForCurrentThread(locale);
            weakHandle = new WeakReference<IcuBreakIteratorHandle>(breaker.HandleForTesting);
        });

        worker.Start();
        worker.Join();
        Assert.NotNull(weakHandle);
        return weakHandle!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe BreakEnumerator StartDetachedEnumeration(
        Locale locale,
        char* ptr,
        int textLength,
        out WeakReference<LineBreaker> weakBreaker,
        out WeakReference<IcuBreakIteratorHandle> weakHandle)
    {
        var breaker = new LineBreaker(locale);
        weakBreaker = new WeakReference<LineBreaker>(breaker);
        weakHandle = new WeakReference<IcuBreakIteratorHandle>(breaker.HandleForTesting);
        return breaker.Enumerate(ptr, textLength);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe WeakReference<IcuBreakIteratorHandle> AllocateUnreachableHandle(
        IntPtr nativeHandle,
        IntPtr libraryHandle,
        object sessionToken)
    {
        var handle = new IcuBreakIteratorHandle(nativeHandle, &OnNativeClose, libraryHandle, sessionToken);
        return new WeakReference<IcuBreakIteratorHandle>(handle);
    }

    private static List<Slice> CollectBreakSlicesWithManager(Locale locale, string text)
    {
        var result = new List<Slice>();
        unsafe
        {
            fixed (char* ptr = text)
            {
                foreach (var slice in LineBreakerManager.Enumerate(locale, ptr, text.Length))
                    result.Add(slice);
            }
        }
        return result;
    }

    private static (float Height, TextRect[] Rects) MeasureLayoutBaseline(string text, float width)
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length));
        var box = new TextBox(0f, 0f, width, 400f, text, formatTree, locale: new Locale("en_US"));

        var rects = new TextRect[text.Length + 1];
        for (var i = 0; i <= text.Length; i++)
            rects[i] = box.GetVisibleCharRect(i);

        return (box.MeasureVisibleContentHeight(), rects);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive<T>(WeakReference<T> weakRef) where T : class =>
        weakRef.TryGetTarget(out _);

    private static void ForceFullGc()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
