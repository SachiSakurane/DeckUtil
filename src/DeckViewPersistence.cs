using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace DeckUtil;

internal static class DeckViewPersistence
{
    private static readonly ConditionalWeakTable<IRunState, Dictionary<ulong, Session>> Runs = new();
    private static readonly ConditionalWeakTable<NDeckViewScreen, Session> Screens = new();
    private static readonly AccessTools.FieldRef<RunManager, long> RunStartTime =
        AccessTools.FieldRefAccess<RunManager, long>("_startTime");

    public static void Attach(NDeckViewScreen screen, Player player, List<SortingOrders> priority)
    {
        var session = Screens.GetValue(screen, _ => GetRunSession(player));
        var restored = ReadSortPriority(session);
        if (restored.Length != 0)
        {
            priority.Clear();
            priority.AddRange(restored);
        }
        else
        {
            session.State.SortPriority = priority.ToArray();
        }
    }

    public static IReadOnlyList<SortingOrders> GetSortPriority(Player player) => ReadSortPriority(GetRunSession(player));

    private static SortingOrders[] ReadSortPriority(Session session) =>
        session.State.SortPriority.Where(Enum.IsDefined).Distinct().ToArray();

    public static State ForScreen(NDeckViewScreen screen) => GetScreenSession(screen).State;

    public static void SaveSort(NDeckViewScreen screen, IReadOnlyList<SortingOrders> priority)
    {
        ForScreen(screen).SortPriority = priority.ToArray();
        Save(screen);
    }

    public static void Save(NDeckViewScreen screen)
    {
        var session = GetScreenSession(screen);
        if (session.Path is not null)
        {
            Write(session.Path, session.State);
        }
    }

    private static Session GetScreenSession(NDeckViewScreen screen) =>
        Screens.GetValue(screen, _ => new Session(new State(), null));

    private static Session GetRunSession(Player player)
    {
        if (player.RunState is not { } run)
        {
            return new Session(new State(), null);
        }

        var players = Runs.GetOrCreateValue(run);
        if (!players.TryGetValue(player.NetId, out var session))
        {
            long start = RunStartTime(RunManager.Instance);
            var saves = SaveManager.Instance;
            string? path = start > 0 && saves.IsProfileInitialized
                ? Path.Combine(ProjectSettings.GlobalizePath("user://deckutil/deck-view"),
                    FormattableString.Invariant($"{saves.CurrentProfileId}-{start}-{run.Rng.Seed}-{player.NetId}.json"))
                : null;
            session = new Session(path is null ? new State() : Read(path), path);
            players.Add(player.NetId, session);
        }
        return session;
    }

    private static State Read(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(path));
            return new State
            {
                SortPriority = state?.SortPriority ?? [],
                ClosedSections = state?.ClosedSections ?? [],
            };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new State();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning($"[DeckUtil] Could not read deck view settings: {ex.Message}");
            return new State();
        }
    }

    private static void Write(string path, State state)
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state));
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[DeckUtil] Could not write deck view settings: {ex.Message}");
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"[DeckUtil] Could not remove incomplete deck view settings: {cleanup.Message}");
            }
        }
    }

    internal readonly record struct ClosedSection(DeckSortGroups.GroupKind Kind, int Key);

    internal sealed class State
    {
        public SortingOrders[] SortPriority { get; set; } = [];
        public HashSet<ClosedSection> ClosedSections { get; init; } = [];
    }

    private sealed record Session(State State, string? Path);
}
