using System.Globalization;
using SourceApi.Fake;

// Standalone fake for manual runs and for pointing a real service at it:
//   dotnet run --project src/SourceApi.Fake -- --urls http://127.0.0.1:5080 --capacity 8 --rows 10000
var url = Arg("--urls", "http://127.0.0.1:5080");
var capacity = int.Parse(Arg("--capacity", "8"), CultureInfo.InvariantCulture);
var rows = int.Parse(Arg("--rows", "10000"), CultureInfo.InvariantCulture);

await using var fake = await FakeSourceApi.StartAsync(FakeApiOptions.RealisticTimings(capacity), url);
fake.Data.Generate("Customer", columns: 60, Enumerable.Range(1, rows));
fake.Journal.Updated("Customer", Enumerable.Range(1, rows));

Console.WriteLine($"Source API fake listening on {fake.BaseAddress} (capacity {capacity}, {rows} Customer rows). Ctrl+C to stop.");
Console.WriteLine($"Counters: {new Uri(fake.BaseAddress, "/_fake/stats")}");

var stop = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.TrySetResult();
};
await stop.Task;

string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}
