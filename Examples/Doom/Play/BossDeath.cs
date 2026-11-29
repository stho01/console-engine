namespace Doom.Play;

/// <summary>
/// What happens when the last boss of a map dies (Doom's <c>A_BossDeath</c>, for Doom and The Ultimate Doom):
/// <list type="bullet">
/// <item>E1M8, every Baron of Hell: the floors tagged 666 lower to the lowest neighbouring floor.</item>
/// <item>E2M8, the Cyberdemon, and E3M8, the Spider Mastermind: the level ends.</item>
/// <item>E4M6, the Cyberdemon: the doors tagged 666 open fast and stay open.</item>
/// <item>E4M8, the Spider Mastermind: the floors tagged 666 lower to the lowest neighbouring floor.</item>
/// </list>
/// </summary>
public static class BossDeath
{
    //**********************************************************
    //** fields
    //**********************************************************

    /// <summary>The sector tag the boss specials move.</summary>
    public const int SectorTag = 666;

    private static readonly LineAction LowerFloor =
        new(0, LineTrigger.Walk, false, LineEffect.FloorLowerToLowest, LineActions.FloorSpeed);

    private static readonly LineAction OpenDoor =
        new(0, LineTrigger.Walk, false, LineEffect.DoorOpenStay, LineActions.FastDoorSpeed);

    private static readonly LineAction ExitLevel = new(0, LineTrigger.Walk, false, LineEffect.Exit);

    //**********************************************************
    //** public methods
    //**********************************************************

    /// <summary>
    /// The special that the death of the last thing with editor number <paramref name="doomEdNum"/> starts on map
    /// <paramref name="map"/>, or null when that death means nothing there.
    /// </summary>
    public static LineAction Find(string map, int doomEdNum) => (map, doomEdNum) switch
    {
        ("E1M8", ThingTypes.BaronOfHell) => LowerFloor,
        ("E2M8", ThingTypes.Cyberdemon) => ExitLevel,
        ("E3M8", ThingTypes.SpiderMastermind) => ExitLevel,
        ("E4M6", ThingTypes.Cyberdemon) => OpenDoor,
        ("E4M8", ThingTypes.SpiderMastermind) => LowerFloor,
        _ => null
    };
}
