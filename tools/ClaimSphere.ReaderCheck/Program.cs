// Stage 14d: reads every sample PDF with the C# reader and with the running Python Document Reader, and compares
// what ClaimSphere ends up with (after its checker) field by field. Exit code 0 only when every file matches.
//
//   export READER_SHARED_KEY="<the key the Python service was started with>"   # never printed
//   dotnet run --project tools/ClaimSphere.ReaderCheck -- [--url http://localhost:5050] [--ai Groq <model> [--ai-files 3]]
//
// --ai also sends the first few estimates to the AI through Python and shows what ClaimSphere's checker made of the
// answers. AI answers vary from run to run, so they are shown, not compared.
using System.Text.Json;
using ClaimSphere.Api.Services.Ai;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

var url = Option("--url") ?? "http://localhost:5050";
var aiIndex = Array.IndexOf(args, "--ai");
var (aiProvider, aiModel) = aiIndex >= 0 && aiIndex + 2 < args.Length ? (args[aiIndex + 1], args[aiIndex + 2]) : (null, null);
var aiFiles = int.TryParse(Option("--ai-files"), out var n) ? n : 3;
var key = Environment.GetEnvironmentVariable("READER_SHARED_KEY");
if (key is not { Length: >= 32 })
{
    Console.Error.WriteLine("Set READER_SHARED_KEY to the key the Python service was started with (at least 32 characters).");
    return 2;
}

var root = RepoRoot();
var files = Directory.GetFiles(Path.Combine(root, "sample-documents"), "*.pdf", SearchOption.AllDirectories)
    .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}live{Path.DirectorySeparatorChar}"))
    .OrderBy(f => f, StringComparer.Ordinal)
    .ToList();

var csharp = new CSharpEstimateReader(new NoAi());
var python = new PythonEstimateReader(new HttpClient(),
    Options.Create(new DocumentReaderOptions { Engine = "Python", BaseUrl = url, SharedKey = key }),
    NullLogger<PythonEstimateReader>.Instance);

Console.WriteLine($"Comparing the C# reader with the Python reader at {url} on {files.Count} sample PDFs.\n");
int same = 0, read = 0, different = 0;
var estimates = new List<string>();
foreach (var file in files)
{
    var name = Path.GetRelativePath(Path.Combine(root, "sample-documents"), file);
    var bytes = await File.ReadAllBytesAsync(file);
    var byCSharp = await csharp.ReadLayoutAsync(file, bytes);
    string result;
    try
    {
        var byPython = await python.ReadLayoutAsync(file, bytes);
        if (Json(byCSharp) == Json(byPython))
        {
            same++;
            if (byCSharp is not null)
            {
                read++;
                estimates.Add(file);
            }
            result = byCSharp is null ? "same    (not an estimate layout)" : $"same    {byCSharp.Lines.Count} lines, total {byCSharp.Total:N2}";
        }
        else
        {
            different++;
            result = $"DIFFERENT\n          C#:     {Json(byCSharp)}\n          Python: {Json(byPython)}";
        }
    }
    catch (DocumentReaderUnavailableException ex)
    {
        different++;
        result = $"PYTHON UNAVAILABLE: {ex.Message}";
    }

    Console.WriteLine($"  {result,-45} {name}");
}

Console.WriteLine($"\n{same} of {files.Count} PDFs read the same ({read} estimates read by the layout rules, "
    + $"{same - read} not an estimate layout for either); {different} different.");

if (aiProvider is not null && aiModel is not null)
{
    Console.WriteLine($"\nAI through Python ({aiProvider}, {aiModel}), first {aiFiles} estimates. Answers vary; shown, not compared:");
    var provider = new ResolvedAiProvider(aiProvider, new AiProviderOptions(), aiModel);
    foreach (var file in estimates.Take(aiFiles))
    {
        var bytes = await File.ReadAllBytesAsync(file);
        var layout = await csharp.ReadLayoutAsync(file, bytes);
        string shown;
        try
        {
            var answer = await python.AskAiAsync(file, bytes, provider, TimeSpan.FromSeconds(90));
            var checkedAnswer = answer.Json is null ? null : EstimateExtractionParser.Parse(answer.Json);
            shown = checkedAnswer is null
                ? "the checker could not use the answer"
                : $"{checkedAnswer.Lines.Count} lines, total {checkedAnswer.Total:N2} (rules: {layout!.Lines.Count} lines, {layout.Total:N2})"
                  + (checkedAnswer.Warnings.Count > 0 ? $"; warnings: {string.Join(" ", checkedAnswer.Warnings)}" : "");
        }
        catch (Exception ex) when (ex is AiUnavailableException or DocumentReaderUnavailableException)
        {
            shown = $"unavailable: {ex.Message}";
        }

        Console.WriteLine($"  {shown}  {Path.GetFileName(file)}");
    }
}

return different == 0 ? 0 : 1;

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static string Json(RepairEstimateExtraction? reading) => JsonSerializer.Serialize(reading);

static string RepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "sample-documents")))
        {
            return dir.FullName;
        }
    }

    throw new DirectoryNotFoundException("sample-documents not found above " + AppContext.BaseDirectory);
}

// The C# reader is only used for layouts here; it never asks the AI.
sealed class NoAi : IAiTextService
{
    public Task<string> CompleteJsonAsync(AiRequest request, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("The reader check never asks the AI through C#.");
}
