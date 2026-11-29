using System;
using System.IO;
using Doom.Wad;
using NUnit.Framework;

namespace Doom.Tests;

public class WadLocatorTests
{
    [Test]
    public void Candidates_Always_TryDoom1BeforeFreedoom()
    {
        var candidates = WadLocator.Candidates();

        var shareware = candidates.FindIndex(path => Path.GetFileName(path) == WadLocator.ShareWareName);
        var freedoom = candidates.FindIndex(path => Path.GetFileName(path) == WadLocator.FreedoomName);

        Assert.That(shareware, Is.GreaterThanOrEqualTo(0));
        Assert.That(freedoom, Is.GreaterThan(shareware));
    }

    [Test]
    public void Candidates_Always_IncludeLowerCaseFreedoomInWadFolderNextToExe()
    {
        var expected = Path.Combine(AppContext.BaseDirectory, "wad", "freedoom1.wad");

        Assert.That(WadLocator.Candidates(), Does.Contain(expected));
    }
}
