using System;
using System.Collections.Generic;
using CyberFish.Core;
using CyberFish.Native;

namespace CyberFish.Sim
{
    /// <summary>
    /// 群游（boids）与硬碰撞求解。
    /// - 分离：距离 &lt; 1.6 × 平均体长，避免鱼体重叠；
    /// - 对齐 / 聚合：同种权重 1.35 倍，异种 1.0，聚合半径 3.4 × 平均体长；
    /// - 被拎起的鱼会以更大的影响半径推开周围的鱼。
    /// 全部使用平方距离，O(n²/2)，60 条鱼的开销远低于 0.6ms。
    /// </summary>
    internal static class Flock
    {
        /// <summary>分离半径 / 平均体长的倍数。</summary>
        public const float SeparationScale = 1.6f;
        /// <summary>
        /// 聚合半径 / 平均体长的倍数。取值过大会让 30 条鱼缩成一整团、长时间挤在同一块屏幕上，
        /// 看起来就是"别的屏幕一条鱼都没有"。3.4 倍可以形成几撮小群，同时保持群游感。
        /// </summary>
        public const float CohesionScale = 3.4f;
        /// <summary>同种鱼的群游权重倍数（过强会让整群收缩成一坨）。</summary>
        public const float SameSpeciesWeight = 1.35f;
        /// <summary>分离力最大幅度（避免拥挤时把鱼弹飞）。</summary>
        public const float MaxSeparation = 1.6f;

        public static void Step(List<Fish> fish, FishContext ctx, float dt)
        {
            if (fish == null || fish.Count == 0) return;
            Compute(fish, ctx);
            for (int i = 0; i < fish.Count; i++)
            {
                fish[i].Update(dt, ctx);
            }
            ResolveCollisions(fish, ctx.World);
        }

        /// <summary>只计算群游累计量，不推进模拟（自检 / 调试用）。</summary>
        public static void Compute(List<Fish> fish, FishContext ctx)
        {
            int n = fish.Count;
            if (n == 0) return;

            for (int i = 0; i < n; i++)
            {
                fish[i].ClearFlock();
            }
            if (n < 2) return;

            for (int i = 0; i < n; i++)
            {
                Fish a = fish[i];
                bool aHeld = a.State == FishState.Held;
                for (int j = i + 1; j < n; j++)
                {
                    Fish b = fish[j];
                    bool bHeld = b.State == FishState.Held;
                    if (aHeld && bHeld) continue;

                    float len = a.BodyRadius + b.BodyRadius;
                    float cohR = len * CohesionScale;
                    float cohRSq = cohR * cohR;

                    Vec2 delta = b.Pos - a.Pos;
                    float dSq = delta.LengthSq;
                    if (dSq > cohRSq) continue;
                    if (dSq < 0.0001f)
                    {
                        dSq = 0.0001f;
                        delta = new Vec2(0.01f, 0f);
                    }
                    float d = (float)Math.Sqrt(dSq);

                    // ---------- 分离 ----------
                    float sepR = len * SeparationScale;
                    if (aHeld || bHeld) sepR *= 1.35f;
                    if (d < sepR)
                    {
                        float away = 1f - d / sepR;
                        float wa = aHeld ? 0f : a.TraitSocial * (bHeld ? 2.4f : 1f);
                        float wb = bHeld ? 0f : b.TraitSocial * (aHeld ? 2.4f : 1f);
                        float total = wa + wb;
                        if (total > 0.0001f)
                        {
                            Vec2 unit = delta / d;
                            if (wa > 0f) a.FlockSep = a.FlockSep - unit * (away * (wa / total) * 2.2f);
                            if (wb > 0f) b.FlockSep = b.FlockSep + unit * (away * (wb / total) * 2.2f);
                        }
                    }

                    // ---------- 对齐 + 聚合 ----------
                    if (d < cohR && !aHeld && !bHeld)
                    {
                        bool same = a.Spec == b.Spec;
                        float w = same ? SameSpeciesWeight : 1f;
                        w *= 0.35f + 0.65f * (1f - d / cohR);
                        Vec2 headingB = Vec2.FromAngle(b.Angle) * w;
                        Vec2 headingA = Vec2.FromAngle(a.Angle) * w;

                        a.FlockAli = a.FlockAli + headingB;
                        a.FlockAliWeight += w;
                        a.FlockCoh = a.FlockCoh + b.Pos * w;
                        a.FlockCohWeight += w;

                        b.FlockAli = b.FlockAli + headingA;
                        b.FlockAliWeight += w;
                        b.FlockCoh = b.FlockCoh + a.Pos * w;
                        b.FlockCohWeight += w;

                        if (same)
                        {
                            a.FlockSameCount++;
                            b.FlockSameCount++;
                        }
                        a.FlockNeighborCount++;
                        b.FlockNeighborCount++;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                Fish f = fish[i];
                float m = f.FlockSep.Length;
                if (m > MaxSeparation)
                {
                    f.FlockSep = f.FlockSep * (MaxSeparation / m);
                }
            }
        }

        /// <summary>
        /// 硬碰撞：把重叠的鱼互相推开，保证鱼体不重叠。
        /// 判定阈值取 0.98 ×（两鱼体半径之和），即几乎不允许目视可见的重叠；
        /// 被拎起的鱼位置由鼠标决定，所以只把对方推开。
        /// </summary>
        public static void ResolveCollisions(List<Fish> fish, World world)
        {
            int n = fish.Count;
            if (n < 2) return;

            for (int iter = 0; iter < 4; iter++)
            {
                for (int i = 0; i < n; i++)
                {
                    Fish a = fish[i];
                    bool aHeld = a.State == FishState.Held;
                    for (int j = i + 1; j < n; j++)
                    {
                        Fish b = fish[j];
                        bool bHeld = b.State == FishState.Held;
                        if (aHeld && bHeld) continue;

                        float minD = (a.BodyRadius + b.BodyRadius) * 0.98f;
                        Vec2 delta = b.Pos - a.Pos;
                        float dSq = delta.LengthSq;
                        if (dSq >= minD * minD) continue;

                        float d = (float)Math.Sqrt(dSq);
                        Vec2 dir;
                        if (d < 0.0001f)
                        {
                            dir = new Vec2(1f, 0f);
                            d = 0.0001f;
                        }
                        else
                        {
                            dir = delta / d;
                        }
                        float overlap = minD - d;

                        if (aHeld)
                        {
                            b.Pos = b.Pos + dir * overlap;
                            b.PushedByCollision = true;
                        }
                        else if (bHeld)
                        {
                            a.Pos = a.Pos - dir * overlap;
                            a.PushedByCollision = true;
                        }
                        else
                        {
                            Vec2 push = dir * (overlap * 0.5f);
                            a.Pos = a.Pos - push;
                            b.Pos = b.Pos + push;
                            a.PushedByCollision = true;
                            b.PushedByCollision = true;
                        }
                    }
                }
            }

            if (world == null) return;
            for (int i = 0; i < n; i++)
            {
                Fish f = fish[i];
                if (!f.PushedByCollision) continue;
                if (f.State == FishState.Held) continue;
                Vec2 p = world.NearestWater(f.Pos, f.BodyRadius);
                if (p.DistanceSqTo(f.Pos) > 0.25f) f.Pos = p;
            }
        }
    }

    /// <summary>
    /// 放养逻辑：混养分配、每屏数量上限、名字去重、初始落点。
    /// Aquarium.SyncFish 与 SimSelfTest 共用，保证测试走的是同一条生产路径。
    /// </summary>
    internal static class FishStocking
    {
        public static int EffectiveCount(int requested, Settings settings, int activeDisplays)
        {
            int screens = activeDisplays < 1 ? 1 : activeDisplays;
            int cap = Settings.EffectiveFishCap(screens);
            int n = requested;
            int low = settings != null ? Settings.MinFishCount : 1;
            if (n < low) n = low;
            if (n > cap) n = cap;
            return n;
        }

        public static void Apply(List<Fish> fish, int requested, string speciesId, Settings settings,
            World world, Random rng)
        {
            Apply(fish, requested, speciesId, settings, world, rng, false);
        }

        /// <summary>
        /// repoolSpecies=true 时按鱼种池重新分配所有鱼（刚开混养 / 鱼种池变化）；
        /// 否则保留已记录的单条鱼种（尊重玩家逐条指定的鱼种），新鱼按池轮换。
        /// </summary>
        public static void Apply(List<Fish> fish, int requested, string speciesId, Settings settings,
            World world, Random rng, bool repoolSpecies)
        {
            if (fish == null) return;
            if (rng == null) rng = Rng.Shared;

            int screens = (world != null && world.Active.Count > 0) ? world.Active.Count : 1;
            int count = EffectiveCount(requested, settings, screens);
            bool mixed = settings != null && settings.MixedSpecies;
            List<string> pool = mixed ? MixedPool(settings) : null;
            bool repool = mixed && (fish.Count == 0 || repoolSpecies);
            int existing = fish.Count;

            while (fish.Count > count) fish.RemoveAt(fish.Count - 1);

            HashSet<string> used = new HashSet<string>();
            for (int i = 0; i < fish.Count; i++)
            {
                Fish f = fish[i];
                FishRecord rec = RecordFor(settings, i);
                bool isNew = i >= existing;
                string wantId = SpeciesIdAt(i, speciesId, mixed, pool, rec, repool, isNew);
                SpeciesDef want = Species.ById(wantId);

                if (rec != null) f.ApplyTraits(rec);
                if (f.Spec != want) f.SetSpecies(want);
                if (rec != null && rec.SpeciesId != want.Id) rec.SpeciesId = want.Id;
                if (string.IsNullOrEmpty(f.Name)) f.Name = Species.DefaultName(want, i);
                f.Name = UniqueName(f.Name, used);
                AssignHome(f, i, screens, world);
            }

            while (fish.Count < count)
            {
                int i = fish.Count;
                FishRecord rec = RecordFor(settings, i);
                string wantId = SpeciesIdAt(i, speciesId, mixed, pool, rec, repool, true);
                SpeciesDef want = Species.ById(wantId);
                Fish f = new Fish();
                f.Init(want, Species.DefaultName(want, i), world, rng);
                if (rec != null) f.ApplyTraits(rec);
                if (f.Spec != want) f.SetSpecies(want);
                if (rec != null && rec.SpeciesId != want.Id) rec.SpeciesId = want.Id;
                f.Name = UniqueName(f.Name, used);
                AssignHome(f, i, screens, world);
                PlaceNewFish(f, fish, world, rng);
                fish.Add(f);
            }
        }

        /// <summary>把记录里的个性 / 偏好同步到现存鱼（不改变数量与鱼种分配）。</summary>
        public static void ApplyTraits(List<Fish> fish, Settings settings)
        {
            if (fish == null || settings == null) return;
            HashSet<string> used = new HashSet<string>();
            for (int i = 0; i < fish.Count; i++)
            {
                Fish f = fish[i];
                FishRecord rec = RecordFor(settings, i);
                if (rec != null) f.ApplyTraits(rec);
                if (string.IsNullOrEmpty(f.Name)) f.Name = Species.DefaultName(f.Spec, i);
                f.Name = UniqueName(f.Name, used);
            }
        }

        private static string SpeciesIdAt(int index, string speciesId, bool mixed, List<string> pool,
            FishRecord rec, bool repool, bool isNewFish)
        {
            if (mixed)
            {
                // 已有鱼且玩家单独指定过鱼种（记录里的鱼种在池中）时保留，不覆盖
                if (!repool && !isNewFish && rec != null && !string.IsNullOrEmpty(rec.SpeciesId)
                    && PoolHas(pool, rec.SpeciesId))
                {
                    return rec.SpeciesId;
                }
                if (pool != null && pool.Count > 0) return pool[index % pool.Count];
                return Species.All[index % Species.All.Length].Id;
            }
            if (!string.IsNullOrEmpty(speciesId)) return speciesId;
            return "koi";
        }

        private static bool PoolHas(List<string> pool, string id)
        {
            if (pool == null) return false;
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] == id) return true;
            }
            return false;
        }

        private static List<string> MixedPool(Settings settings)
        {
            List<string> result = new List<string>(Species.All.Length);
            if (settings != null && settings.SpeciesPool != null)
            {
                for (int i = 0; i < settings.SpeciesPool.Count; i++)
                {
                    string id = settings.SpeciesPool[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    SpeciesDef spec;
                    if (!Species.TryById(id, out spec)) continue;
                    bool dup = false;
                    for (int k = 0; k < result.Count; k++)
                    {
                        if (result[k] == id)
                        {
                            dup = true;
                            break;
                        }
                    }
                    if (!dup) result.Add(id);
                }
            }
            if (result.Count == 0)
            {
                for (int i = 0; i < Species.All.Length; i++) result.Add(Species.All[i].Id);
            }
            return result;
        }

        private static FishRecord RecordFor(Settings settings, int index)
        {
            if (settings == null) return null;
            if (index < settings.Fish.Count) return settings.Fish[index];
            return settings.RecordAt(index);
        }

        private static void AssignHome(Fish f, int index, int screens, World world)
        {
            int idx = index % screens;
            f.HomeDisplayIndex = idx;
            DisplayInfo d = world != null ? world.GetActive(null, idx) : null;
            f.HomeDisplay = d != null ? d.Device : "";
        }

        private static string UniqueName(string name, HashSet<string> used)
        {
            if (string.IsNullOrEmpty(name)) name = "鱼";
            if (used.Add(name)) return name;
            int n = 2;
            while (n < 1000)
            {
                string candidate = name + "·" + n;
                if (used.Add(candidate)) return candidate;
                n++;
            }
            return name;
        }

        private static void PlaceNewFish(Fish f, List<Fish> existing, World world, Random rng)
        {
            if (world == null || world.Active.Count == 0) return;
            DisplayInfo d = world.GetActive(f.HomeDisplay, f.HomeDisplayIndex);
            if (d == null) return;

            float margin = f.BodyRadius + 16f;
            float minGap = f.BodyRadius + 34f;
            float minGapSq = minGap * minGap;
            Vec2 best = f.Pos;
            float bestScore = -1f;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Vec2 p = world.ZonePoint(d, rng, margin, f.ZoneCode, f.DepthCode);
                float nearest = float.MaxValue;
                for (int k = 0; k < existing.Count; k++)
                {
                    float dsq = existing[k].Pos.DistanceSqTo(p);
                    if (dsq < nearest) nearest = dsq;
                }
                if (nearest > bestScore)
                {
                    bestScore = nearest;
                    best = p;
                }
                if (nearest >= minGapSq) break;
            }
            f.Pos = best;
            f.WanderTarget = best;
            f.WanderTimer = 0.5f + (float)rng.NextDouble() * 2f;
        }
    }
}
