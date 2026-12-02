using BenchmarkDotNet.Running;
using HeadlessTextBox.Benchmarks.Infrastructure;

namespace HeadlessTextBox.Benchmarks;

public static class Program
{
    public static void Main(string[] args)
    {
        IcuBootstrap.EnsureInitialized();
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
