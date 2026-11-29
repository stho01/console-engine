using System.Collections.Generic;
using ConsoleEngine.Ecs;
using Doom.Components;
using Doom.Play;
using Doom.Tests.Fakes;
using NUnit.Framework;

namespace Doom.Tests;

public class BossTests
{
    private static readonly PlayerCommand Idle = new();

    /// <summary>Longer than any death animation (10 frames of 5 tics).</summary>
    private const int DeathTics = 60;

    private static void Run(Level level, int tics)
    {
        for (var i = 0; i < tics; i++)
            level.Tick(Idle);
    }

    private static Entity Spawn(Level level, int doomEdNum, float x = 200, float y = 128)
    {
        var entity = level.Spawn(ThingTypes.Find(doomEdNum), x, y, float.NaN);
        level.Tick(Idle);
        return entity;
    }

    private static void Kill(Level level, Entity entity) =>
        level.Damage(entity, Entity.Null, Entity.Null, 10000);

    [TestCase("E1M8", ThingTypes.BaronOfHell, LineEffect.FloorLowerToLowest)]
    [TestCase("E2M8", ThingTypes.Cyberdemon, LineEffect.Exit)]
    [TestCase("E3M8", ThingTypes.SpiderMastermind, LineEffect.Exit)]
    [TestCase("E4M6", ThingTypes.Cyberdemon, LineEffect.DoorOpenStay)]
    [TestCase("E4M8", ThingTypes.SpiderMastermind, LineEffect.FloorLowerToLowest)]
    public void Find_BossMap_ReturnsItsSpecial(string map, int doomEdNum, LineEffect effect)
    {
        Assert.That(BossDeath.Find(map, doomEdNum).Effect, Is.EqualTo(effect));
    }

    [TestCase("E1M1", ThingTypes.Cyberdemon)]
    [TestCase("E2M8", ThingTypes.SpiderMastermind)]
    [TestCase("E1M8", ThingTypes.Cyberdemon)]
    public void Find_OtherMapOrKind_ReturnsNull(string map, int doomEdNum)
    {
        Assert.That(BossDeath.Find(map, doomEdNum), Is.Null);
    }

    [Test]
    public void Tick_LastCyberdemonDiesOnE2M8_ExitsTheLevel()
    {
        using var level = TestWad.CreateLevel(mapName: "E2M8");
        var cyberdemon = Spawn(level, ThingTypes.Cyberdemon);

        Kill(level, cyberdemon);
        Run(level, DeathTics);

        Assert.That(level.World.Get<Thing>(cyberdemon).State, Is.EqualTo(ThingState.Dead));
        Assert.That(level.Exited, Is.True);
    }

    [Test]
    public void Tick_SpiderMastermindDyingOnE3M8_ExitsOnlyWhenTheDeathAnimationEnds()
    {
        using var level = TestWad.CreateLevel(mapName: "E3M8");
        var spider = Spawn(level, ThingTypes.SpiderMastermind, 128);

        Kill(level, spider);
        Run(level, 5);
        Assert.That(level.Exited, Is.False);
        Run(level, DeathTics);

        Assert.That(level.Exited, Is.True);
    }

    [Test]
    public void Tick_CyberdemonDiesWhileAnotherLives_DoesNotExit()
    {
        using var level = TestWad.CreateLevel(mapName: "E2M8");
        var first = Spawn(level, ThingTypes.Cyberdemon, 200, 60);
        Spawn(level, ThingTypes.Cyberdemon, 200, 196);

        Kill(level, first);
        Run(level, DeathTics);

        Assert.That(level.Exited, Is.False);
    }

    [Test]
    public void Tick_CyberdemonDiesOnAnotherMap_DoesNotExit()
    {
        using var level = TestWad.CreateLevel();
        var cyberdemon = Spawn(level, ThingTypes.Cyberdemon);

        Kill(level, cyberdemon);
        Run(level, DeathTics);

        Assert.That(level.Exited, Is.False);
    }

    [Test]
    public void Tick_LastCyberdemonDiesOnE4M6_OpensTheDoorTagged666()
    {
        using var level = TestWad.CreateLevel(mapName: "E4M6");
        var door = level.Map.Sectors[TestWad.DoorSector];
        var cyberdemon = Spawn(level, ThingTypes.Cyberdemon);

        Kill(level, cyberdemon);
        Run(level, DeathTics + 20);

        Assert.That(level.Exited, Is.False);
        Assert.That(door.CeilingHeight, Is.GreaterThan(door.FloorHeight));
    }

    [Test]
    public void RadiusDamage_NextToBosses_LeavesThemUnhurt()
    {
        using var level = TestWad.CreateLevel();
        var cyberdemon = Spawn(level, ThingTypes.Cyberdemon, 200, 60);
        var spider = Spawn(level, ThingTypes.SpiderMastermind, 128, 196);

        level.RadiusDamage(level.Player.Body, Entity.Null, 1000);

        Assert.That(level.World.Get<Thing>(cyberdemon).Health, Is.EqualTo(4000));
        Assert.That(level.World.Get<Thing>(spider).Health, Is.EqualTo(3000));
    }

    [Test]
    public void Tick_CyberdemonAttack_FiresThreeRockets()
    {
        using var level = TestWad.CreateLevel(new PlayerLoadout { Health = 100 });
        var cyberdemon = Spawn(level, ThingTypes.Cyberdemon);
        var info = ThingTypes.Find(ThingTypes.Cyberdemon);
        level.World.Get<Monster>(cyberdemon).Target = level.Player.Body;
        level.World.Get<Thing>(cyberdemon).State = ThingState.Attack;
        Animator.Play(ref level.World.Get<Animation>(cyberdemon), info, AnimationClip.Attack, 8, false);
        var rockets = new HashSet<Entity>();
        var missiles = level.World.Query(Query.With<Missile>());

        for (var tic = 0; tic < info.Monster.AttackFrames.Length * 8; tic++)
        {
            level.Tick(Idle);
            foreach (var chunk in missiles.GetChunks())
            {
                foreach (var entity in chunk.Entities[..chunk.Count])
                    rockets.Add(entity);
            }
        }

        Assert.That(rockets, Has.Count.EqualTo(3));
    }
}
