using System.Reflection;
using System.Text.Json;

public static class Checks
{
    public static void That(bool condition, string message = "Assertion failed")
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    public static void Equal<T>(T expected, T actual)
    {
        That(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}, observed {actual}");
    }
    public static JsonElement Fixture(string name) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".json")));
    public static async Task<int> RunAsync(Assembly assembly)
    {
        int failed = 0, passed = 0, blocked = 0;
        foreach (var m in assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public|BindingFlags.Static))
                     .Where(m=>m.Name.StartsWith("Test_")).OrderBy(m=>m.Name))
        {
            try
            {
                if (m.Invoke(null, null) is Task work) await work;
                Console.WriteLine("PASS " + m.Name);
                passed++;
            }
            catch(Exception ex)
            {
                var e = ex.GetBaseException();
                if (e.Message.StartsWith("Missing control ")) Console.WriteLine(e.Message);
                if(e is Blocked) { Console.WriteLine($"BLOCKED {m.Name} {e.Message}"); blocked++; continue; }
                Console.WriteLine($"FAIL {m.Name} {e.GetType().Name} {e.StackTrace?.Split('\n').FirstOrDefault(l=>l.Contains("/tests/") && !l.Contains("/tests/Checks.cs"))}");
                failed++;
            }
        }
        Console.WriteLine($"Total {passed + failed + blocked} Passed {passed} Failed {failed} Blocked {blocked}");
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}

public sealed class Blocked(string reason):Exception(reason);


