using Doom.Maps;
using Doom.Play;
using Doom.Rendering;
using Doom.Rendering.Meshes;
using Doom.Wad;
using NUnit.Framework;

namespace Doom.Tests;

/// <summary>
/// Plays every map of a real WAD for a few seconds and renders it with both views. Needs a WAD where
/// <see cref="WadLocator"/> looks (set <c>DOOM_WAD</c>, e.g. to <c>Examples/Doom/wad/freedoom1.wad</c> after
/// <c>Examples/Doom/get-freedoom.ps1</c>); ignored without one, as in CI.
/// </summary>
[Category("RealWad")]
public class RealWadTests
{
    private const int Tics = 35 * 10;

    [Test]
    public void EveryMap_PlayedAndRendered_DoesNotThrow()
    {
        var path = WadLocator.Find();
        if (path == null)
            Assert.Ignore("No WAD found (set DOOM_WAD)");

        var assets = GameAssets.Load(path);
        Assert.That(assets.Maps, Is.Not.Empty);
        var frame = new FrameBuffer(Layout.High.ViewWidth, Layout.High.ViewHeight);
        var world = new WorldRenderer(frame, assets.Palette, assets.Textures);

        foreach (var name in assets.Maps)
        {
            var map = MapLoader.Load(assets.Wad, name, assets.Textures);
            using var level = Level.Create(map, assets.Textures, assets.Sprites, new PlayerLoadout());
            var mesh = new MeshRenderer(frame, assets.Palette, assets.Textures, map);
            var sky = assets.SkyFor(name);
            for (var tic = 0; tic < Tics; tic++)
            {
                var command = new PlayerCommand { Forward = 1, Turn = tic % 70 < 35 ? 0.3f : -0.3f, Fire = true };
                level.Tick(command);
                if (tic % 35 != 0)
                    continue;

                ref var body = ref level.PlayerBody;
                var camera = new Camera(body.X, body.Y, level.Player.ViewZ, body.Angle);
                world.Render(level, camera, sky);
                mesh.Render(level, camera, sky);
            }

            TestContext.Out.WriteLine($"{name}: {map.Things.Length} things, {level.Stats.TotalKills} monsters");
        }
    }
}
