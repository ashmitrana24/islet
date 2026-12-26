// A dependency-free test runner: `dotnet run --project tests/Islet.Tests`.
using System.Reflection;
using Islet.Tests;

int failed = 0, passed = 0;
foreach (var method in typeof(Tests).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
{
    try { method.Invoke(null, null); passed++; }
    catch (TargetInvocationException e) { failed++; Console.WriteLine($"FAIL {method.Name}: {e.InnerException?.Message}"); }
}
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
