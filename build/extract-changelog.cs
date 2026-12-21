#!/usr/bin/env -S dotnet --

using System.Text.RegularExpressions;

if (args is not [var inputFile, var generatedFile, var outputFile])
{
    return Fail("Usage: extract-changelog.cs CHANGELOG.md GENERATED.md OUTPUT.md");
}

if (!File.Exists(inputFile))
{
    return Fail($"Error: {inputFile} was not found.");
}

var text = await File.ReadAllTextAsync(inputFile);
var heading = new Regex(@"^## [0-9]+\.[0-9]+\.[0-9]", RegexOptions.Multiline | RegexOptions.CultureInvariant,
    TimeSpan.FromSeconds(1));
var matches = heading.Matches(text);
if (matches.Count == 0)
{
    return Fail($"Error: No version heading found in {inputFile}.");
}

var start = matches[0].Index;
var end = matches.Count > 1 ? matches[1].Index : text.Length;
var notes = text[start..end].TrimEnd();
var generated = FilterPullRequests(await File.ReadAllLinesAsync(generatedFile));
if (generated.Length > 0)
{
    notes += "\n\n" + generated;
}

await File.WriteAllTextAsync(outputFile, notes + "\n");
return 0;

static string FilterPullRequests(string[] lines)
{
    var entry = new Regex(
        @"^\* (?<type>[a-z]+)(?:\((?<scopes>[^)]*)\))?!?: .* by @\S+ in https://github\.com/\S+/pull/\d+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    var maintenanceTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "build", "chore", "ci", "docs", "refactor", "style", "test" };
    var maintenanceScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "build", "ci", "deps", "release", "renovate", "tests" };

    var kept = lines.Where(line =>
    {
        var match = entry.Match(line);
        if (!match.Success)
        {
            return true;
        }

        if (maintenanceTypes.Contains(match.Groups["type"].Value))
        {
            return false;
        }

        var scopes = match.Groups["scopes"].Value;
        return scopes.Length == 0 || !scopes.Split(',', StringSplitOptions.TrimEntries).All(maintenanceScopes.Contains);
    });

    const string emptySection = @"^## [^\n]*\n(?:[ \t]*\n)*(?=## |\*\*Full Changelog\*\*|\z)";
    return Regex.Replace(string.Join('\n', kept) + "\n", emptySection, "", RegexOptions.Multiline,
        TimeSpan.FromSeconds(1)).Trim();
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
