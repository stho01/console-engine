using System;
using System.Collections.Generic;
using System.IO;

namespace Doom.Wad;

/// <summary>
/// Finds the WAD to play: the path in the <c>DOOM_WAD</c> environment variable, else the shareware <c>DOOM1.WAD</c>,
/// else Freedoom's <c>freedoom1.wad</c> (what <c>Examples/Doom/get-freedoom.ps1</c> downloads), each in upper or lower
/// case, next to the exe, in the working directory, or in a <c>wad</c> folder in either.
/// </summary>
public static class WadLocator
{
    //**********************************************************
    //** fields
    //**********************************************************

    public const string EnvironmentVariable = "DOOM_WAD";
    public const string ShareWareName = "DOOM1.WAD";
    public const string FreedoomName = "FREEDOOM1.WAD";

    private static readonly string[] FileNames = [ShareWareName, FreedoomName];

    //**********************************************************
    //** public methods
    //**********************************************************

    /// <summary>Every path that is tried, in order.</summary>
    public static List<string> Candidates()
    {
        var candidates = new List<string>();
        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            candidates.Add(fromEnvironment);

        foreach (var fileName in FileNames)
        {
            foreach (var folder in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                candidates.Add(Path.Combine(folder, fileName));
                candidates.Add(Path.Combine(folder, fileName.ToLowerInvariant()));
                candidates.Add(Path.Combine(folder, "wad", fileName));
                candidates.Add(Path.Combine(folder, "wad", fileName.ToLowerInvariant()));
            }
        }

        return candidates;
    }

    /// <summary>The first existing candidate, or null.</summary>
    public static string Find()
    {
        foreach (var candidate in Candidates())
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
