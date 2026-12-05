using BenchmarkDotNet.Running;
using HeadlessEdit.Benchmarks.Infrastructure;

namespace HeadlessEdit.Benchmarks;

public static class Program
{
    public static void Main(string[] args)
    {
        IcuBootstrap.EnsureInitialized();
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
