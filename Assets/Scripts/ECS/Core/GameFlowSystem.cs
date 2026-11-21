using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.ECS
{
    /// <summary>
    /// The game loop state machine:
    /// Boot → MapSelect → (LoadMap) Preparation → Battle → Victory/Defeat → Preparation.
    /// City sieges (İş 4, Docs/specs/2026-11-21-kusatma-kampanyasi-tasarim.md): a battle that neither kills
    /// every civilian nor is the last round ends in RoundOver → Continue → next round on the same, damaged
    /// city (no rebuild: RequestRefit); after MaxRounds the city is saved (Defeat). A fallen city → Continue →
    /// MapSelect. A defeat / new run stays on the same map; ChangeMap goes back to MapSelect.
    /// Consumes <see cref="GameCommand"/>s from the UI and turns ability usages into
    /// <see cref="AbilityRequest"/>s (charge bookkeeping lives here, effects in SwarmAbilitySystem).
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(HordeSimulationGroup), OrderFirst = true)]
    public partial struct GameFlowSystem : ISystem
    {
        private EntityQuery _units;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameState>();
            state.RequireForUpdate<GameConfig>();
            _units = SystemAPI.QueryBuilder().WithAll<UnitComponent>().Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var gameEntity = SystemAPI.GetSingletonEntity<GameState>();
            var config = SystemAPI.GetSingleton<GameConfig>();
            var upgrades = SystemAPI.HasSingleton<HordeUpgrades>() ? SystemAPI.GetSingleton<HordeUpgrades>() : HordeUpgrades.Default;
            var game = SystemAPI.GetComponent<GameState>(gameEntity);
            var commands = SystemAPI.GetBuffer<GameCommand>(gameEntity);
            var charges = SystemAPI.GetBuffer<AbilityCharge>(gameEntity);
            var requests = SystemAPI.GetBuffer<AbilityRequest>(gameEntity);
            var paint = SystemAPI.GetBuffer<SpawnPaintCell>(gameEntity);
            float dt = SystemAPI.Time.DeltaTime;

            // ---------------- Boot ----------------
            if (game.Phase == GamePhase.Boot)
            {
                bool ready = SystemAPI.HasSingleton<CastleState>() &&
                             SystemAPI.HasSingleton<SpawnSettingsComponent>() &&
                             SystemAPI.HasSingleton<FlowFieldTagComponent>() &&
                             SystemAPI.HasSingleton<BattlefieldData>();
                if (!ready) return;
                game.Run = 0;
                game.Phase = GamePhase.MapSelect; // waits for LoadMap (city or empty field)
            }

            // ---------------- Commands ----------------
            for (int i = 0; i < commands.Length; i++)
            {
                var cmd = commands[i];
                switch (cmd.Type)
                {
                    case GameCommandType.StartBattle:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            game.Phase = GamePhase.Battle;
                            game.BattleTime = 0f;
                            game.UnitsKilled = 0;
                            game.BiomassEarned = 0f;
                            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
                            RememberSpawnDirection(ref state, game.SpawnPoint);
                        }
                        break;

                    case GameCommandType.BuyCharge:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            int idx = FindCharge(charges, (AbilityType)cmd.Arg);
                            if (idx >= 0)
                            {
                                var c = charges[idx];
                                if (game.RaidPoints >= c.Cost && c.Charges < config.MaxChargesPerAbility)
                                {
                                    c.Charges++;
                                    c.Bought++;
                                    game.RaidPoints -= c.Cost;
                                    charges[idx] = c;
                                }
                            }
                        }
                        break;

                    case GameCommandType.SellCharge:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            int idx = FindCharge(charges, (AbilityType)cmd.Arg);
                            if (idx >= 0 && charges[idx].Bought > 0)
                            {
                                var c = charges[idx];
                                c.Charges--;
                                c.Bought--;
                                game.RaidPoints += c.Cost;
                                charges[idx] = c;
                            }
                        }
                        break;

                    case GameCommandType.SetSpawnPoint:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            if (IsSpawnAllowed(ref state, cmd.Position, config))
                            {
                                game.SpawnPoint = cmd.Position;
                                game.SpawnChosen = 1;
                                game.SpawnPainted = 0;
                                paint.Clear();
                                game.RequestClearUnits = 1;
                                game.RequestSpawn = 1;
                            }
                            else
                            {
                                var p = new float3(cmd.Position.x, 0f, cmd.Position.y);
                                SystemAPI.GetBuffer<FxEvent>(gameEntity).Add(new FxEvent
                                {
                                    Type = FxType.SpawnRejected, From = p, To = p, Radius = 2f
                                });
                            }
                        }
                        break;

                    case GameCommandType.ResetSpawnPoint:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            game.SpawnChosen = 0;
                            game.SpawnPainted = 0;
                            paint.Clear();
                            game.RequestClearUnits = 1;
                            game.RequestSpawn = 1;
                        }
                        break;

                    case GameCommandType.PaintSpawn:
                        if (game.Phase == GamePhase.Preparation)
                        {
                            int budget = SpawnPaintBudget(game, config);
                            PaintSpawnCells(ref state, cmd.Position, cmd.Arg, budget, config, paint, out bool anyAllowed);
                            if (!anyAllowed)
                            {
                                var p = new float3(cmd.Position.x, 0f, cmd.Position.y);
                                SystemAPI.GetBuffer<FxEvent>(gameEntity).Add(new FxEvent
                                {
                                    Type = FxType.SpawnRejected, From = p, To = p, Radius = 2f
                                });
                            }
                            // strokes add up (several areas are fine); the horde moves on ApplySpawnPaint, not per dab
                        }
                        break;

                    case GameCommandType.ApplySpawnPaint:
                        if (game.Phase == GamePhase.Preparation && paint.Length > 0)
                        {
                            game.SpawnPainted = 1;
                            game.SpawnChosen = 0;
                            game.RequestClearUnits = 1;
                            game.RequestSpawn = 1;
                        }
                        break;

                    case GameCommandType.UseAbility:
                        if (game.Phase == GamePhase.Battle)
                        {
                            int idx = FindCharge(charges, (AbilityType)cmd.Arg);
                            if (idx >= 0 && charges[idx].Charges > 0)
                            {
                                var c = charges[idx];
                                c.Charges--;
                                charges[idx] = c;
                                requests.Add(new AbilityRequest { Type = c.Type, Position = cmd.Position });
                            }
                        }
                        break;

                    case GameCommandType.Surrender:
                        // city siege: "Geri çekil" ends the round, the survivors come back next round
                        if (game.Phase == GamePhase.Battle) EndRound(ref game, config);
                        break;

                    case GameCommandType.Continue:
                        if (game.Phase == GamePhase.RoundOver)
                        {
                            game.Wave++;
                            BeginRound(ref game, charges, config, upgrades);
                        }
                        else if (game.Phase == GamePhase.Victory && game.HasCivilians == 1)
                        {
                            // the city fell: no persistence between cities, pick the next one
                            game.Phase = GamePhase.MapSelect;
                            game.RequestSpawn = 0;
                            game.RequestClearUnits = 1;
                            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
                            game.CarriedUnits = 0;
                        }
                        else if (game.Phase == GamePhase.Victory)
                        {
                            game.Wave++;
                            BeginPreparation(ref game, charges, paint, config, upgrades, newRun: false);
                        }
                        else if (game.Phase == GamePhase.Defeat)
                        {
                            game.Run++;
                            game.Wave = 1;
                            BeginPreparation(ref game, charges, paint, config, upgrades, newRun: true);
                        }
                        break;

                    case GameCommandType.RestartRun:
                        if (game.Phase == GamePhase.MapSelect) break; // no map yet
                        game.Run++;
                        game.Wave = 1;
                        BeginPreparation(ref game, charges, paint, config, upgrades, newRun: true);
                        break;

                    case GameCommandType.LoadMap:
                        // MapData is already in place (HordeBridge); MapBuildSystem picks it up
                        if (game.Phase == GamePhase.MapSelect)
                        {
                            game.Run++;
                            game.Wave = 1;
                            BeginPreparation(ref game, charges, paint, config, upgrades, newRun: true);
                        }
                        break;

                    case GameCommandType.ChangeMap:
                        if (game.Phase == GamePhase.Preparation || game.Phase == GamePhase.Victory ||
                            game.Phase == GamePhase.Defeat || game.Phase == GamePhase.RoundOver)
                        {
                            game.Phase = GamePhase.MapSelect;
                            game.RequestSpawn = 0;
                            game.RequestClearUnits = 1;
                            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
                        }
                        break;
                }
            }
            commands.Clear();

            // safety: without a presentation layer nobody drains FX events
            var fx = SystemAPI.GetBuffer<FxEvent>(gameEntity);
            if (fx.Length > 512) fx.Clear();

            // ---------------- Battle tick ----------------
            if (game.Phase == GamePhase.Battle && game.RequestSpawn == 0)
            {
                game.BattleTime += dt;
                if (game.DecoyTimeLeft > 0f) game.DecoyTimeLeft = math.max(0f, game.DecoyTimeLeft - dt);
                if (game.BlackoutTime > 0f) game.BlackoutTime = math.max(0f, game.BlackoutTime - dt);
                if (game.FearTime > 0f) game.FearTime = math.max(0f, game.FearTime - dt);

                game.UnitsAlive = _units.CalculateEntityCount();
                game.UnitsKilled = math.max(0, game.UnitsSpawned - game.UnitsAlive);
                game.BiomassEarned = game.UnitsKilled * config.BiomassPerKill + game.CiviliansCaught * config.BiomassPerCivilian;

                // city maps: every civilian must be gone; otherwise the citadel (empty field)
                bool won = game.HasCivilians == 1 ? game.CiviliansAlive == 0 : game.CitadelDestroyed == 1;
                if (won)
                    EndBattle(ref game, config, victory: true);
                else if (game.UnitsAlive == 0)
                    EndRound(ref game, config);
                else if (game.HasCivilians == 0 && game.BattleTime >= config.BattleTimeLimit)
                    EndBattle(ref game, config, victory: false); // the empty field keeps its time limit
            }
            else if (game.Phase == GamePhase.Preparation && game.RequestSpawn == 0)
            {
                game.UnitsAlive = _units.CalculateEntityCount();
            }

            SystemAPI.SetComponent(gameEntity, game);
        }

        private static void BeginPreparation(ref GameState game, DynamicBuffer<AbilityCharge> charges, DynamicBuffer<SpawnPaintCell> paint,
            in GameConfig config, in HordeUpgrades upgrades, bool newRun)
        {
            game.Phase = GamePhase.Preparation;
            if (game.Wave < 1) game.Wave = 1;
            game.BattleTime = 0f;
            game.UnitsKilled = 0;
            game.BiomassEarned = 0f;
            game.CitadelDestroyed = 0;
            game.ResultBanked = 0;
            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
            game.RequestCastleBuild = 1;
            game.RequestSpawn = 1;
            game.RequestCivilians = 1;
            game.CiviliansCaught = 0;
            game.CiviliansEscaped = 0;
            game.NoShelterTime = 0f;
            game.SpawnChosen = 0; // the window (and grid coords) may change: default point until the player picks
            game.SpawnPainted = 0;
            paint.Clear();
            game.CarriedUnits = 0;
            game.RequestRefit = 0;
            if (newRun) game.NewRun = 1;
            game.RaidPoints = config.BaseRaidPoints + config.RaidPointsPerWave * (game.Wave - 1) + upgrades.BonusRaidPoints;

            for (int i = 0; i < charges.Length; i++)
            {
                var c = charges[i];
                c.Charges = 0;
                c.Bought = 0;
                charges[i] = c;
            }
        }

        /// <summary>
        /// City defense memory: which of 8 directions (seen from the window center) the horde attacked from.
        /// The defense AI strengthens the routes from those directions next wave; reset on a new run.
        /// </summary>
        private void RememberSpawnDirection(ref SystemState state, float2 spawnPoint)
        {
            if (!SystemAPI.HasSingleton<CastleMemory>() || !SystemAPI.HasSingleton<GridSettingsComponent>()) return;
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var center = new float2(grid.GridWidth, grid.GridHeight) * 0.5f;
            int d = SpawnRules.Octant(center, spawnPoint);
            var e = SystemAPI.GetSingletonEntity<CastleMemory>();
            var m = SystemAPI.GetComponent<CastleMemory>(e);
            if (d < 4) m.SpawnDirs0[d]++; else m.SpawnDirs1[d - 4]++;
            SystemAPI.SetComponent(e, m);
        }

        /// <summary>Most cells the brush may paint: the horde can't be spread thinner than UnitsPerSpawnCell per cell.</summary>
        public static int SpawnPaintBudget(in GameState game, in GameConfig config)
        {
            int perCell = math.max(1, config.UnitsPerSpawnCell);
            int units = math.max(1, game.UnitsSpawned);
            return (units + perCell - 1) / perCell;
        }

        /// <summary>
        /// Adds every allowed (<see cref="SpawnRules.IsAllowed"/>) cell within <paramref name="radius"/> of the
        /// brush center that isn't painted yet, until <paramref name="budget"/> cells are painted.
        /// Returns how many were added; <paramref name="anyAllowed"/> tells whether the brush touched any allowed cell.
        /// </summary>
        private int PaintSpawnCells(ref SystemState state, float2 position, int radius, int budget, in GameConfig config,
            DynamicBuffer<SpawnPaintCell> paint, out bool anyAllowed)
        {
            anyAllowed = false;
            if (!SystemAPI.HasSingleton<GridSettingsComponent>() || !SystemAPI.HasSingleton<FlowFieldTagComponent>())
                return 0;
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var buffer = SystemAPI.GetBuffer<FlowFieldCellComponent>(SystemAPI.GetSingletonEntity<FlowFieldTagComponent>());
            int width = grid.GridWidth, height = grid.GridHeight;
            if (buffer.Length != width * height) return 0;
            var flow = buffer.AsNativeArray();

            int2 center = GridUtils.WorldToGrid(new float3(position.x, 0f, position.y), grid.GridOrigin,
                grid.CellSize > 0f ? grid.CellSize : 1f);
            int r = math.clamp(radius, 0, 12);
            int added = 0;
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dz * dz > r * r) continue;
                var cell = center + new int2(dx, dz);
                if (!SpawnRules.IsAllowed(cell, width, height, grid.TargetCell, config, flow, grid.ProtectHalf, grid.SecondProtect)) continue;
                anyAllowed = true;
                if (paint.Length >= budget) continue;
                int idx = cell.y * width + cell.x;
                bool exists = false;
                for (int i = 0; i < paint.Length; i++)
                    if (paint[i].Index == idx) { exists = true; break; }
                if (exists) continue;
                paint.Add(new SpawnPaintCell { Index = idx });
                added++;
            }
            return added;
        }

        /// <summary>
        /// Validates a clicked spawn point against the current flow field (Preparation: the field was
        /// solved when the wave began, so Distance is valid).
        /// </summary>
        private bool IsSpawnAllowed(ref SystemState state, float2 position, in GameConfig config)
        {
            if (!SystemAPI.HasSingleton<GridSettingsComponent>() || !SystemAPI.HasSingleton<FlowFieldTagComponent>())
                return false;
            var grid = SystemAPI.GetSingleton<GridSettingsComponent>();
            var flow = SystemAPI.GetBuffer<FlowFieldCellComponent>(SystemAPI.GetSingletonEntity<FlowFieldTagComponent>());
            if (flow.Length != grid.GridWidth * grid.GridHeight) return false;
            int2 cell = GridUtils.WorldToGrid(new float3(position.x, 0f, position.y), grid.GridOrigin,
                grid.CellSize > 0f ? grid.CellSize : 1f);
            return SpawnRules.IsAllowed(cell, grid.GridWidth, grid.GridHeight, grid.TargetCell, config, flow.AsNativeArray(), grid.ProtectHalf, grid.SecondProtect);
        }

        private static void EndBattle(ref GameState game, in GameConfig config, bool victory)
        {
            game.Phase = victory ? GamePhase.Victory : GamePhase.Defeat;
            // a city pays more the sooner it falls; the empty field pays more for later waves
            int bonus = !victory ? 0
                : game.HasCivilians == 1 ? config.VictoryBiomassBonus * math.max(1, config.MaxRounds + 1 - game.Wave)
                : config.VictoryBiomassBonus * game.Wave;
            game.BiomassEarned = game.UnitsKilled * config.BiomassPerKill + game.CiviliansCaught * config.BiomassPerCivilian + bonus;
            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
        }

        /// <summary>
        /// The horde is spent or retreats. City siege before the last round: RoundOver (the survivors are carried
        /// over); otherwise the battle is lost (the city is saved / the castle held).
        /// </summary>
        private static void EndRound(ref GameState game, in GameConfig config)
        {
            if (game.HasCivilians == 1 && game.Wave < math.max(1, config.MaxRounds))
            {
                game.Phase = GamePhase.RoundOver;
                game.BiomassEarned = game.UnitsKilled * config.BiomassPerKill + game.CiviliansCaught * config.BiomassPerCivilian;
                game.CarriedUnits = (int)(game.UnitsAlive * math.saturate(config.RoundCarryFraction));
                game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
                return;
            }
            EndBattle(ref game, config, victory: false);
        }

        /// <summary>
        /// Next round of a city siege: same window, same city, no new civilians; the defense is repaired
        /// (RequestRefit), the horde respawns with the survivors. The spawn choice is kept (same grid).
        /// </summary>
        private static void BeginRound(ref GameState game, DynamicBuffer<AbilityCharge> charges, in GameConfig config,
            in HordeUpgrades upgrades)
        {
            game.Phase = GamePhase.Preparation;
            game.BattleTime = 0f;
            game.UnitsKilled = 0;
            game.BiomassEarned = 0f;
            game.CitadelDestroyed = 0;
            game.ResultBanked = 0;
            game.DecoyTimeLeft = 0f;
                game.BlackoutTime = 0f;
                game.FearTime = 0f;
            game.RequestRefit = 1;
            game.RequestClearUnits = 1;
            game.RequestSpawn = 1;
            game.CiviliansCaught = 0;
            game.CiviliansEscaped = 0;
            game.NoShelterTime = 0f;
            game.RaidPoints = config.BaseRaidPoints + config.RaidPointsPerWave * (game.Wave - 1) + upgrades.BonusRaidPoints;
            for (int i = 0; i < charges.Length; i++)
            {
                var c = charges[i];
                c.Charges = 0;
                c.Bought = 0;
                charges[i] = c;
            }
        }

        private static int FindCharge(DynamicBuffer<AbilityCharge> charges, AbilityType type)
        {
            for (int i = 0; i < charges.Length; i++)
                if (charges[i].Type == type) return i;
            return -1;
        }
    }
}
