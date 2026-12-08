using System.Numerics;
using System.Reflection;
using System.Diagnostics;

namespace Marionette.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute { }

/// <summary>Tiny zero-dependency test runner: discovers [Test] methods and runs them.</summary>
public static class TestRunner
{
    public static int Main()
    {
        var methods = Assembly.GetExecutingAssembly()
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<TestAttribute>() is not null)
            .OrderBy(m => m.DeclaringType!.Name).ThenBy(m => m.Name)
            .ToList();

        Console.WriteLine($"marionette tests: {methods.Count} tests");
        int pass = 0, fail = 0;
        var sw = Stopwatch.StartNew();
        foreach (var m in methods)
        {
            var t = Stopwatch.StartNew();
            string name = $"{m.DeclaringType!.Name}.{m.Name}";
            try
            {
                m.Invoke(null, null);
                t.Stop();
                Console.WriteLine($"  PASS  {name}  ({t.ElapsedMilliseconds} ms)");
                pass++;
            }
            catch (Exception ex)
            {
                t.Stop();
                var inner = ex.InnerException ?? ex;
                Console.WriteLine($"  FAIL  {name}  ({t.ElapsedMilliseconds} ms)");
                Console.WriteLine($"        {inner.Message}");
                fail++;
            }
        }
        sw.Stop();
        Console.WriteLine($"{pass} passed, {fail} failed in {sw.ElapsedMilliseconds} ms");
        return fail == 0 ? 0 : 1;
    }
}

public static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Near(float a, float b, float tol, string message)
    {
        if (MathF.Abs(a - b) > tol)
            throw new InvalidOperationException($"{message} (expected ~{b:0.000}, got {a:0.000}, tol {tol:0.0000})");
    }

    public static void NearVec(Vector3 a, Vector3 b, float tol, string message)
    {
        if ((a - b).Length() > tol)
            throw new InvalidOperationException($"{message} (expected ~{b}, got {a}, tol {tol:0.0000})");
    }
}
