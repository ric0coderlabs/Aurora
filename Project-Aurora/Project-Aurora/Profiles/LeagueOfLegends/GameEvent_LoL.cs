using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AuroraRgb.Modules;
using AuroraRgb.Profiles.LeagueOfLegends.GSI;
using AuroraRgb.Profiles.LeagueOfLegends.GSI.Nodes;
using AuroraRgb.Utils;
using Newtonsoft.Json;

namespace AuroraRgb.Profiles.LeagueOfLegends;

public sealed class GameEventLoL : LightEvent
{
    private static readonly Uri Uri = new("https://127.0.0.1:2999/liveclientdata/allgamedata");

    private readonly HttpClient _client;
    private readonly Func<CancellationToken, Task<bool>> _isGameRunning;
    private readonly object _gate = new();
    private _RootGameData? _allGameData;
    private bool _updatedOnce;
    private bool _disposed;
    private PollSession? _session;
    private Task _worker = Task.CompletedTask;

    private sealed class PollSession
    {
        public readonly CancellationTokenSource Cancellation = new();
        public Task Cancelled = Task.CompletedTask;
    }

    public GameEventLoL() : this(CreateClient(), async token =>
        (await ProcessesModule.RunningProcessMonitor.WaitAsync(token).ConfigureAwait(false))
            .IsProcessRunning("league of legends.exe"))
    {
    }

    private static HttpClient CreateClient()
    {
        // Retain the existing local Riot endpoint certificate behavior.
        var handler = new HttpClientHandler();
        handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        return new HttpClient(handler);
    }

    internal GameEventLoL(HttpClient client, Func<CancellationToken, Task<bool>> isGameRunning)
    {
        _client = client;
        _isGameRunning = isGameRunning;
        GameState = new GameState_LoL();
    }

    public override void OnStart()
    {
        lock (_gate)
        {
            if (_disposed || _session != null) return;
            ClearState();
            var session = new PollSession();
            _session = session;
            var predecessor = _worker;
            // Serialize restart behind the previous worker, even if a
            // transport is slow to observe cancellation.
            _worker = Task.Run(() => PollAsync(session, predecessor));
        }
    }

    public override void OnStop()
    {
        lock (_gate)
        {
            StopLocked();
        }
    }

    private void ClearState()
    {
        _allGameData = null;
        _updatedOnce = false;
        GameState = new GameState_LoL();
    }

    private void StopLocked()
    {
        var session = _session;
        _session = null;
        if (session != null) session.Cancelled = session.Cancellation.CancelAsync();
        ClearState();
    }

    private async Task PollAsync(PollSession session, Task predecessor)
    {
        var token = session.Cancellation.Token;
        try
        {
            await predecessor.ConfigureAwait(false);
            while (!token.IsCancellationRequested)
            {
                _RootGameData? data = null;
                var delay = 1000;
                try
                {
                    if (await _isGameRunning(token).ConfigureAwait(false))
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(3));
                        using var response = await _client.GetAsync(Uri, timeout.Token).ConfigureAwait(false);
                        if (response.IsSuccessStatusCode)
                        {
                            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                            var candidate = JsonConvert.DeserializeObject<_RootGameData>(json);
                            if (candidate is { gameData: not null, activePlayer.championStats: not null })
                            {
                                data = candidate;
                                delay = 250;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception e)
                {
                    // Expected endpoint outages are retried at the bounded
                    // failure interval, not via an immediate recursive trigger.
                    Global.logger.Debug(e, "League live client data unavailable");
                }

                lock (_gate)
                {
                    if (!ReferenceEquals(_session, session) || token.IsCancellationRequested) break;
                    _allGameData = data;
                    _updatedOnce = true;
                }
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            Task cancellation;
            lock (_gate)
            {
                if (ReferenceEquals(_session, session))
                {
                    _session = null;
                    ClearState();
                }
                cancellation = session.Cancelled;
            }
            try { await cancellation.ConfigureAwait(false); }
            finally { session.Cancellation.Dispose(); }
        }
    }

    public override void UpdateTick()
    {
        lock (_gate)
        {
            if (!_updatedOnce) return;
            _updatedOnce = false;
            GameState = BuildState(_allGameData);
        }
    }

    public override void UpdateOverlayLights(AuroraRgb.EffectsEngine.EffectFrame frame)
    {
        UpdateTick();
        base.UpdateOverlayLights(frame);
    }

    private static GameState_LoL BuildState(_RootGameData? data)
    {
        var s = new GameState_LoL();
        if (data is not { gameData: { } match, activePlayer: { championStats: not null } ap })
            return s;

        try
        {
            #region Match

            s.Match.InGame = true;
            s.Match.GameMode = match.gameMode ?? string.Empty;
            s.Match.GameTime = match.gameTime;

            #endregion

            #region Player

            s.Player.Level = ap.level;
            s.Player.Gold = ap.currentGold;
            s.Player.SummonerName = FullRiotId(ap.riotId, ap.riotIdGameName, ap.riotIdTagLine) ?? ap.summonerName ?? string.Empty;

            #region Abilities

            s.Player.Abilities.Q.Level = ap.abilities?.Q?.abilityLevel ?? 0;
            s.Player.Abilities.Q.Name = ap.abilities?.Q?.displayName ?? string.Empty;
            s.Player.Abilities.W.Level = ap.abilities?.W?.abilityLevel ?? 0;
            s.Player.Abilities.W.Name = ap.abilities?.W?.displayName ?? string.Empty;
            s.Player.Abilities.E.Level = ap.abilities?.E?.abilityLevel ?? 0;
            s.Player.Abilities.E.Name = ap.abilities?.E?.displayName ?? string.Empty;
            s.Player.Abilities.R.Level = ap.abilities?.R?.abilityLevel ?? 0;
            s.Player.Abilities.R.Name = ap.abilities?.R?.displayName ?? string.Empty;

            #endregion

            #region Stats

            var stats = ap.championStats;

            s.Player.ChampionStats.AbilityPower = stats.abilityPower;
            s.Player.ChampionStats.Armor = stats.armor;
            s.Player.ChampionStats.ArmorPenetrationFlat = stats.armorPenetrationFlat;
            s.Player.ChampionStats.ArmorPenetrationPercent = stats.armorPenetrationPercent;
            s.Player.ChampionStats.AttackDamage = stats.attackDamage;
            s.Player.ChampionStats.AttackRange = stats.attackRange;
            s.Player.ChampionStats.AttackSpeed = stats.attackSpeed;
            s.Player.ChampionStats.BonusArmorPenetrationPercent = stats.bonusArmorPenetrationPercent;
            s.Player.ChampionStats.BonusMagicPenetrationPercent = stats.bonusMagicPenetrationPercent;
            s.Player.ChampionStats.CooldownReduction = stats.cooldownReduction;
            s.Player.ChampionStats.CritChance = stats.critChance;
            s.Player.ChampionStats.CritDamagePercent = stats.critDamage;
            s.Player.ChampionStats.HealthCurrent = stats.currentHealth;
            s.Player.ChampionStats.HealthRegenRate = stats.healthRegenRate;
            s.Player.ChampionStats.LifeSteal = stats.lifeSteal;
            s.Player.ChampionStats.MagicLethality = stats.magicLethality;
            s.Player.ChampionStats.MagicPenetrationFlat = stats.magicPenetrationFlat;
            s.Player.ChampionStats.MagicPenetrationPercent = stats.magicPenetrationPercent;
            s.Player.ChampionStats.MagicResist = stats.magicResist;
            s.Player.ChampionStats.HealthMax = stats.maxHealth;
            s.Player.ChampionStats.MoveSpeed = stats.moveSpeed;
            s.Player.ChampionStats.PhysicalLethality = stats.physicalLethality;
            s.Player.ChampionStats.ResourceMax = stats.resourceMax;
            s.Player.ChampionStats.ResourceRegenRate = stats.resourceRegenRate;
            s.Player.ChampionStats.ResourceType = EnumUtils.TryParseOr(stats.resourceType ?? string.Empty, true, ResourceType.Unknown);
            s.Player.ChampionStats.ResourceCurrent = stats.resourceValue;
            s.Player.ChampionStats.SpellVamp = stats.spellVamp;
            s.Player.ChampionStats.Tenacity = stats.tenacity;

            #endregion

            #region Runes

            //TODO

            #endregion

            #region allPlayer data

            //there's some data in allPlayers about the user that is not contained in activePlayer...
            var p = FindActivePlayer(ap, data.allPlayers);
            if (p != null)
            {
            s.Player.Champion = EnumUtils.TryParseOr((p.championName ?? string.Empty).Replace(" ", "").Replace("'", "").Replace(".", ""), true, Champion.Unknown);
            s.Player.SpellD = EnumUtils.TryParseOr((p.summonerSpells?.summonerSpellOne?.displayName ?? string.Empty).Replace(" ", ""), true, SummonerSpell.Unknown);
            s.Player.SpellF = EnumUtils.TryParseOr((p.summonerSpells?.summonerSpellTwo?.displayName ?? string.Empty).Replace(" ", ""), true, SummonerSpell.Unknown);
            s.Player.Team = EnumUtils.TryParseOr(p.team ?? string.Empty, true, Team.Unknown);
            s.Player.Position = EnumUtils.TryParseOr(p.position ?? string.Empty, true, Position.Unknown);

            s.Player.IsDead = p.isDead;
            s.Player.RespawnTimer = p.respawnTimer;
            s.Player.Kills = p.scores?.kills ?? 0;
            s.Player.Deaths = p.scores?.deaths ?? 0;
            s.Player.Assists = p.scores?.assists ?? 0;
            s.Player.CreepScore = p.scores?.creepScore ?? 0;
            s.Player.WardScore = p.scores?.wardScore ?? 0;
            }

            #endregion

            #region Events

            var events = data.events?.Events ?? [];
            var drags = events.OfType<_DragonKillEvent>();

            s.Match.InfernalDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "fire", StringComparison.OrdinalIgnoreCase));
            s.Match.EarthDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "earth", StringComparison.OrdinalIgnoreCase));
            s.Match.OceanDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "water", StringComparison.OrdinalIgnoreCase));
            s.Match.CloudDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "air", StringComparison.OrdinalIgnoreCase));
            s.Match.ChemtechDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "chemtech", StringComparison.OrdinalIgnoreCase));
            s.Match.HextechDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "hextech", StringComparison.OrdinalIgnoreCase));
            s.Match.ElderDragonsKilled = drags.Count(d => string.Equals(d.DragonType, "elder", StringComparison.OrdinalIgnoreCase));

            s.Match.BaronsKilled = events.Count(ev => ev is _BaronKillEvent);
            s.Match.HeraldsKilled = events.Count(ev => ev is _HeraldKillEvent);
            s.Match.DragonsKilled = events.Count(ev => ev is _DragonKillEvent);
            s.Match.TurretsKilled = events.Count(ev => ev is _TurretKillEvent);
            s.Match.InhibsKilled = events.Count(ev => ev is _InhibKillEvent);
            s.Match.MapTerrain = EnumUtils.TryParseOr(match.mapTerrain ?? string.Empty, true, MapTerrain.Unknown);

            #endregion

            #region Items

            if (p != null)
            {
            s.Player.Items.Slot1 = GetItem(p, 0);
            s.Player.Items.Slot2 = GetItem(p, 1);
            s.Player.Items.Slot3 = GetItem(p, 2);
            s.Player.Items.Slot4 = GetItem(p, 3);
            s.Player.Items.Slot5 = GetItem(p, 4);
            s.Player.Items.Slot6 = GetItem(p, 5);
            s.Player.Items.Trinket = GetItem(p, 6);
            }

            #endregion

            #endregion
        }
        catch (Exception e)
        {
            Global.logger.Error(e, "Error updating LoL game event");
            return new GameState_LoL();
        }
        return s;
    }

    // Riot IDs include a tagline; never identify a player by game name alone.
    private static string? FullRiotId(string? id, string? name, string? tag)
    {
        if (!string.IsNullOrWhiteSpace(id)) return id;
        return !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(tag)
            ? name + "#" + tag : null;
    }

    private static _AllPlayer? FindActivePlayer(_ActivePlayer active, System.Collections.Generic.IList<_AllPlayer>? roster)
    {
        if (roster == null) return null;
        var activeId = FullRiotId(active.riotId, active.riotIdGameName, active.riotIdTagLine);
        if (activeId != null)
        {
            var matches = roster.Where(p => p != null &&
                string.Equals(activeId, FullRiotId(p.riotId, p.riotIdGameName, p.riotIdTagLine), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length != 0) return matches.Length == 1 ? matches[0] : null;
        }
        if (string.IsNullOrWhiteSpace(active.summonerName)) return null;
        // Retain old payload support, but do not let a legacy name override
        // two different full identities or choose an ambiguous roster entry.
        var legacy = roster.Where(p => p != null &&
            string.Equals(active.summonerName, p.summonerName, StringComparison.Ordinal) &&
            (activeId == null || FullRiotId(p.riotId, p.riotIdGameName, p.riotIdTagLine) == null))
            .Take(2).ToArray();
        return legacy.Length == 1 ? legacy[0] : null;
    }

    /// <summary>
    /// Tries to find an item from the nth <paramref name="slot"/>. Returns the item if it finds it, or an empty item otherwise.
    /// </summary>
    /// <param name="p"></param>
    /// <param name="slot"></param>
    /// <returns></returns>
    private static SlotNode GetItem(_AllPlayer p, int slot)
    {
        var newItem = p.items?.FirstOrDefault(item => item?.slot == slot);

        return newItem == null ? new SlotNode() : new SlotNode(newItem);
    }

    public override void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            StopLocked();
            // Do not block the UI/render thread on an uncooperative transport.
            // Dispose the client to cancel pending HTTP operations.
            _client.Dispose();
        }
        base.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        Dispose();
        Task worker;
        lock (_gate) worker = _worker;
        await worker.ConfigureAwait(false);
    }
}
