using BenchmarkDotNet.Running;
using SpanMemoryDemo.Benchmarks;

namespace SpanMemoryDemo;

public static class Program
{
    public static int Main(string[] args)
    {
        DemoRuntime.LogFilePath = Path.Combine(AppContext.BaseDirectory, "logs.txt");

        if (args.Length > 0 && string.Equals(args[0], "--generate", StringComparison.OrdinalIgnoreCase))
        {
            SampleDataGenerator.Generate(DemoRuntime.LogFilePath);
            Console.WriteLine($"Generated sample file: {DemoRuntime.LogFilePath}");
            return 0;
        }

        if (args.Length > 0 && string.Equals(args[0], "--benchmark", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(DemoRuntime.LogFilePath))
            {
                SampleDataGenerator.Generate(DemoRuntime.LogFilePath);
            }

            _ = BenchmarkRunner.Run<LineSearchBenchmarks>();
            _ = BenchmarkRunner.Run<FieldExtractionBenchmarks>();
            _ = BenchmarkRunner.Run<AsyncPipelineBenchmarks>();
            return 0;
        }

        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run -- --generate");
        Console.WriteLine("  dotnet run -c Release -- --benchmark");
        Console.WriteLine();
        // BenchmarkDotNet should be run in Release mode for valid results.
        Console.WriteLine("Note: run benchmarks in Release mode.");

        return 0;
    }
}

public static class DemoRuntime
{
    public static string LogFilePath { get; set; } = Path.Combine(AppContext.BaseDirectory, "logs.txt");

    static DemoRuntime()
    {
        if (!File.Exists(LogFilePath))
            SampleDataGenerator.Generate(LogFilePath);
    }
}
