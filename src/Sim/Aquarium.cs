using System;
using System.Collections.Generic;
using System.Drawing;
using CyberFish.Core;

namespace CyberFish.Sim
{
    internal enum HitKind
    {
        None,
        Fish,
        Food
    }

    internal class HitResult
    {
        public HitKind Kind;
        public Fish Fish;
        public Food Food;
    }

    /// <summary>整个水族箱：鱼、食物、粒子，以及它们的更新与绘制调度。</summary>
    internal class Aquarium
    {
        public World World = new World();
        public List<Fish> Fish = new List<Fish>();
        public List<Food> Food = new List<Food>();
        public ParticleSystem Particles = new ParticleSystem();

        public const int MaxFood = 22;

        private readonly List<Fish> _drawOrder = new List<Fish>(16);
        private readonly FishContext _ctx = new FishContext();
        private readonly List<string> _filter = new List<string>(4);
        private readonly List<Native.DisplayInfo> _newlyActive = new List<Native.DisplayInfo>(4);
        private readonly List<Fish> _repopulated = new List<Fish>(8);
        private readonly List<RectangleF> _decorGone = new List<RectangleF>(4);
        private RectangleF _lastDecorParticles;
        private Settings _settings;
        private bool _filterKnown;
        private bool _mixKnown;
        private bool _lastMixed;
        private string _lastMixSig = "";
        // 整群巡游锚点（v3.7.2）：锚点缓慢游遍整个桌面，鱼的目标点围绕它采样，
        // 这样鱼群既保持群游，又会整体移动到每块屏的边缘，而不是只在中间打转。
        private Vec2 _roamCenter;
        private Vec2 _roamTarget;
        private float _roamTimer;
        private bool _roamInit;
        private int _roamIndex;
        private readonly List<Vec2> _roamLandmarks = new List<Vec2>(20);
        private float _occupancyTimer;

        /// <summary>当前水域允许的鱼数量上限（每屏最多 20 条）。</summary>
        public int FishLimit
        {
            get { return Settings.EffectiveFishCap(World.Active.Count > 0 ? World.Active.Count : 1); }
        }

        public void ApplyDisplays(Native.DisplaySet set)
        {
            World.Apply(set, _filterKnown ? _filter : null);
            _roamInit = false;
            PullFishInside(20f);
        }

        /// <summary>
        /// 整群巡游锚点：锚点按"地标巡回"移动 —— 每块屏的四个角（内缩一点）+ 中心轮流成为目标，
        /// 锚点用指数逼近慢慢移过去，鱼的目标点围绕锚点采样。这样鱼群整体会被带着走遍每块屏，
        /// 并且会真的到达屏幕的左右上下边缘（修复"只在屏幕中间靠近接缝处游"）。
        /// </summary>
        private void UpdateRoamAnchor(float dt)
        {
            if (!_roamInit || _roamLandmarks.Count != World.Active.Count * 5)
            {
                BuildRoamLandmarks();
                _roamInit = true;
                _roamIndex = 0;
                _roamTimer = 1.5f;
                _roamTarget = _roamLandmarks.Count > 0 ? _roamLandmarks[0] : new Vec2(400f, 300f);
                _roamCenter = _roamTarget;
            }
            _roamTimer -= dt;
            if (_roamTimer <= 0f)
            {
                _roamTimer = 9f + (float)Rng.Shared.NextDouble() * 5f;
                if (_roamLandmarks.Count > 0)
                {
                    _roamIndex = (_roamIndex + 1) % _roamLandmarks.Count;
                    _roamTarget = _roamLandmarks[_roamIndex];
                }
            }
            float k = Mathf.Clamp01(dt * 0.55f);
            _roamCenter = _roamCenter + (_roamTarget - _roamCenter) * k;
            if (!World.IsWater(_roamCenter, 1f)) _roamCenter = World.NearestWater(_roamCenter, 120f);
        }

        private void BuildRoamLandmarks()
        {
            _roamLandmarks.Clear();
            if (World.Active.Count == 0) return;

            // 先找出最左 / 最右屏：这两块屏的竖直外缘最容易"一辈子到不了"，必须排在最前面。
            int leftIdx = 0, rightIdx = 0;
            for (int i = 1; i < World.Active.Count; i++)
            {
                if (World.Active[i].Work.Left < World.Active[leftIdx].Work.Left) leftIdx = i;
                if (World.Active[i].Work.Right > World.Active[rightIdx].Work.Right) rightIdx = i;
            }

            AddCorner(leftIdx, 0);
            AddCorner(leftIdx, 3);
            if (rightIdx != leftIdx)
            {
                AddCorner(rightIdx, 1);
                AddCorner(rightIdx, 2);
            }

            // 其余屏的四个角交错补上（先左上/右上，再底部），保证每块屏都会被巡到。
            for (int corner = 0; corner < 4; corner++)
            {
                for (int i = 0; i < World.Active.Count; i++)
                {
                    if (i == leftIdx && (corner == 0 || corner == 3)) continue;
                    if (i == rightIdx && (corner == 1 || corner == 2) && rightIdx != leftIdx) continue;
                    AddCorner(i, corner);
                }
            }

            // 每块屏中心（避免总在角落）
            for (int i = 0; i < World.Active.Count; i++)
            {
                Rectangle w = World.Active[i].Work;
                _roamLandmarks.Add(new Vec2(w.Left + w.Width * 0.5f, w.Top + w.Height * 0.5f));
            }
        }

        private void AddCorner(int displayIndex, int corner)
        {
            Rectangle w = World.Active[displayIndex].Work;
            float ins = 90f;
            if (w.Width < 360) ins = w.Width * 0.25f;
            if (w.Height < 360) ins = Mathf.Min(ins, w.Height * 0.25f);
            float x = (corner == 1 || corner == 2) ? w.Right - ins : w.Left + ins;
            float y = (corner == 2 || corner == 3) ? w.Bottom - ins : w.Top + ins;
            _roamLandmarks.Add(new Vec2(x, y));
        }

        /// <summary>
        /// 外缘巡逻：锚点巡游会带着鱼群走遍各屏，但"最左/最右屏的外侧竖边"离鱼群常常太远，
        /// 鱼还没游到就换了目标。这里每 2.5 秒给"离目标边最近的一条鱼"指派一次确定的
        /// 贴边任务（编码 display*2+side，外缘优先），保证每块屏的外侧边都会被真正游到。
        /// </summary>
        private void PatrolOuterEdges(float dt)
        {
            _edgeSweepTimer -= dt;
            if (_edgeSweepTimer > 0f) return;
            _edgeSweepTimer = 2.5f;
            if (Fish.Count == 0 || World.Active.Count == 0) return;

            if (_edgeSlots.Count == 0 || _edgeSlotsScreens != World.Active.Count)
            {
                BuildEdgeSlots();
            }

            int slotIndex = _edgeSweepIndex;
            if (slotIndex >= _edgeSlots.Count) slotIndex = 0; // 屏数变化后旧下标可能越界
            _edgeSweepIndex = (slotIndex + 1) % _edgeSlots.Count;
            int enc = _edgeSlots[slotIndex];
            int displayIndex = enc >> 1;
            bool leftSide = (enc & 1) == 0;
            Native.DisplayInfo d = World.GetActive(null, displayIndex);
            if (d == null) return;

            float margin = 55f;
            Rectangle w = d.Work;
            float y = w.Top + w.Height * (0.25f + 0.5f * (float)Rng.Shared.NextDouble());
            Vec2 p = new Vec2(leftSide ? w.Left + margin : w.Right - margin, y);
            p = World.NearestWater(p, margin);

            Fish best = null;
            float bestSq = float.MaxValue;
            for (int i = 0; i < Fish.Count; i++)
            {
                Fish f = Fish[i];
                if (f.State == FishState.Held) continue;
                float dsq = f.Pos.DistanceSqTo(p);
                // 优先挑"本来就在这块屏上"的鱼：跨屏赶过去太慢，会导致 60 秒内到不了外缘。
                Native.DisplayInfo at = World.DisplayAt(f.Pos);
                if (at != null && at.Device != d.Device) dsq += 900f * 900f;
                if (dsq < bestSq) { bestSq = dsq; best = f; }
            }
            if (best == null) return;
            best.WanderTarget = p;
            best.WanderTimer = 30f;
        }

        /// <summary>
        /// 空屏补给：某块活动屏一条鱼都没有时，把"离这块屏中心最近、且没被拎着"的鱼
        /// 的漫游目标指到屏内（不瞬移，让它自己游过去），并把它记成该屏的 Home。
        /// 取消/重新勾选屏幕后，用户很快就能看到有鱼游回来。
        /// </summary>
        private void EnsureScreenOccupancy()
        {
            if (World.Active.Count <= 1 || Fish.Count == 0) return;
            for (int s = 0; s < World.Active.Count; s++)
            {
                Native.DisplayInfo d = World.Active[s];
                Rectangle w = d.Work;
                if (w.Width <= 0 || w.Height <= 0) continue;

                int count = 0;
                for (int i = 0; i < Fish.Count; i++)
                {
                    Fish f = Fish[i];
                    if (w.Contains((int)f.Pos.X, (int)f.Pos.Y)) count++;
                }
                if (count > 0) continue;

                float cx = w.X + w.Width * 0.5f;
                float cy = w.Y + w.Height * 0.5f;
                Fish best = null;
                float bestD = float.MaxValue;
                for (int i = 0; i < Fish.Count; i++)
                {
                    Fish f = Fish[i];
                    if (f.State == FishState.Held) continue;
                    float dx = f.Pos.X - cx;
                    float dy = f.Pos.Y - cy;
                    float dd = dx * dx + dy * dy;
                    if (dd < bestD)
                    {
                        bestD = dd;
                        best = f;
                    }
                }
                if (best == null) return;

                int jitter = (int)(w.Width * 0.22f);
                float tx = cx + (jitter > 0 ? Rng.Shared.Next(-jitter, jitter) : 0f);
                best.WanderTarget = World.NearestWater(new Vec2(tx, cy), best.BodyRadius + 12f);
                best.WanderTimer = 14f;
                best.HomeDisplay = d.Device;
                best.HomeDisplayIndex = s;
            }
        }

        /// <summary>构建"外缘优先"的贴边任务列表：先最左屏左边、最右屏右边，再其余屏的左右边。</summary>
        private void BuildEdgeSlots()
        {
            _edgeSlots.Clear();
            _edgeSlotsScreens = World.Active.Count;
            _edgeSweepIndex = 0;
            int count = World.Active.Count;
            if (count == 0) return;
            int leftIdx = 0, rightIdx = 0;
            for (int i = 1; i < count; i++)
            {
                if (World.Active[i].Work.Left < World.Active[leftIdx].Work.Left) leftIdx = i;
                if (World.Active[i].Work.Right > World.Active[rightIdx].Work.Right) rightIdx = i;
            }
            _edgeSlots.Add(leftIdx * 2);
            _edgeSlots.Add(rightIdx * 2 + 1);
            for (int i = 0; i < count; i++)
            {
                if (i != leftIdx) _edgeSlots.Add(i * 2);
                if (i != rightIdx) _edgeSlots.Add(i * 2 + 1);
            }
        }

        private readonly List<int> _edgeSlots = new List<int>(8);
        private int _edgeSlotsScreens = -1;
        private float _edgeSweepTimer = 2f;
        private int _edgeSweepIndex;

        private void PullFishInside(float extra)
        {
            for (int i = 0; i < Fish.Count; i++)
            {
                Fish f = Fish[i];
                if (!World.IsWater(f.Pos, f.BodyRadius))
                {
                    f.Pos = World.NearestWater(f.Pos, f.BodyRadius + extra);
                }
                if (World.GetActive(f.HomeDisplay, f.HomeDisplayIndex) == null)
                {
                    Native.DisplayInfo d = World.GetActive(null, f.HomeDisplayIndex);
                    if (d != null) f.HomeDisplay = d.Device;
                }
            }
        }

        /// <summary>设置里勾选的显示器变化时重建水域；每帧只做一次廉价的列表比较。</summary>
        private void RefreshDisplayFilter(Settings settings)
        {
            List<string> wanted = settings != null ? settings.Displays : null;
            int n = wanted != null ? wanted.Count : 0;
            if (_filterKnown && n == _filter.Count)
            {
                bool same = true;
                for (int i = 0; i < n; i++)
                {
                    if (_filter[i] != wanted[i])
                    {
                        same = false;
                        break;
                    }
                }
                if (same) return;
            }
            else if (!_filterKnown && n == 0)
            {
                _filterKnown = true;
                return;
            }

            _filterKnown = true;
            _filter.Clear();
            for (int i = 0; i < n; i++) _filter.Add(wanted[i]);

            // 记录改动前的活动屏，用于判断哪块屏刚刚被重新勾选（需要在上面立刻补鱼）
            List<string> before = new List<string>(World.Active.Count);
            for (int i = 0; i < World.Active.Count; i++) before.Add(World.Active[i].Device);

            World.Apply(World.Displays, _filter);
            PullFishInside(10f);

            // 新激活的屏先记下来：补鱼要等 FishStocking.Apply 重排完 Home 之后再做，
            // 否则刚搬过去的鱼会被 Apply 的轮流 Home 改回别的屏，很快又游走。
            _newlyActive.Clear();
            for (int i = 0; i < World.Active.Count; i++)
            {
                Native.DisplayInfo d = World.Active[i];
                if (before.Contains(d.Device)) continue;
                _newlyActive.Add(d);
            }
        }

        /// <summary>
        /// 某块屏刚被重新勾选时，把离它最近的鱼分配到这块屏上（避免"勾回来却一条鱼都没有"）。
        /// 只搬数量不足均分值的那部分鱼，其余鱼仍靠"回家"牵引自己游过去。
        /// </summary>
        private void RepopulateDisplay(Native.DisplayInfo d)
        {
            if (d == null || Fish.Count == 0 || World.Active.Count == 0) return;
            int inside = 0;
            for (int i = 0; i < Fish.Count; i++)
            {
                if (World.DisplayAt(Fish[i].Pos) == d) inside++;
            }
            int want = Fish.Count / World.Active.Count;
            if (want < 1) want = 1;
            int need = want - inside;
            if (need <= 0) return;

            float cx = d.Work.Left + d.Work.Width * 0.5f;
            float cy = d.Work.Top + d.Work.Height * 0.5f;
            for (int pass = 0; pass < need; pass++)
            {
                Fish best = null;
                float bestSq = float.MaxValue;
                for (int i = 0; i < Fish.Count; i++)
                {
                    Fish f = Fish[i];
                    if (World.DisplayAt(f.Pos) == d) continue;
                    float dx = f.Pos.X - cx;
                    float dy = f.Pos.Y - cy;
                    float dsq = dx * dx + dy * dy;
                    if (dsq < bestSq)
                    {
                        bestSq = dsq;
                        best = f;
                    }
                }
                if (best == null) return;
                best.Pos = World.ZonePoint(d, Rng.Shared, best.BodyRadius + 16f, best.ZoneCode, best.DepthCode);
                best.WanderTarget = best.Pos;
                best.WanderTimer = 2.5f;
                best.HomeDisplay = d.Device;
                best.HomeDisplayIndex = World.Active.IndexOf(d);
                _repopulated.Add(best);
            }
        }

        // ------------------------------------------------------------------
        // 鱼群管理
        // ------------------------------------------------------------------

        public void SyncFish(int count, string speciesId, Settings settings)
        {
            _settings = settings;
            RefreshDisplayFilter(settings);

            // 刚打开混养 / 鱼种池变了：重新分配鱼种；之后保留玩家逐条指定的鱼种
            bool repool = false;
            if (settings != null)
            {
                string sig = MixSignature(settings, speciesId);
                bool mixed = settings.MixedSpecies;
                if (!_mixKnown || mixed != _lastMixed || sig != _lastMixSig)
                {
                    repool = mixed;
                    _mixKnown = true;
                    _lastMixed = mixed;
                    _lastMixSig = sig;
                }
            }
            FishStocking.Apply(Fish, count, speciesId, settings, World, Rng.Shared, repool);

            // 重排完 Home 之后再补鱼：把离新勾选屏最近的鱼分过去，并让它们的 Home 落在该屏。
            if (_newlyActive.Count > 0)
            {
                _repopulated.Clear();
                for (int i = 0; i < _newlyActive.Count; i++) RepopulateDisplay(_newlyActive[i]);
                _newlyActive.Clear();

                // 显示器集合变了：把 Home 重新平均分到各活动屏，避免"某些屏全是家、某些屏没家"，
                // 这样鱼群才会按屏铺开而不是全挤在一块屏上。
                int screens = World.Active.Count;
                for (int i = 0; i < Fish.Count && screens > 0; i++)
                {
                    Native.DisplayInfo d = World.Active[i % screens];
                    Fish[i].HomeDisplay = d.Device;
                    Fish[i].HomeDisplayIndex = i % screens;
                }

                // 刚被搬到新勾选屏的鱼：Home 以"它现在所在的屏"为准，并给一段安稳时间，
                // 否则它们会被上面的轮流 Home 改回别的屏，几秒内又全游走（勾回来却看不到鱼）。
                for (int i = 0; i < _repopulated.Count; i++)
                {
                    Fish f = _repopulated[i];
                    Native.DisplayInfo owner = World.DisplayAt(f.Pos);
                    if (owner == null) continue;
                    f.HomeDisplay = owner.Device;
                    f.HomeDisplayIndex = World.Active.IndexOf(owner);
                    if (f.WanderTimer < 2.5f) f.WanderTimer = 2.5f;
                }
                _repopulated.Clear();
            }
        }

        /// <summary>混养配置签名（是否混养 + 鱼种池），变化时重新分配鱼种。</summary>
        private static string MixSignature(Settings settings, string singleSpecies)
        {
            if (settings == null || !settings.MixedSpecies) return "single:" + (singleSpecies ?? "");
            System.Text.StringBuilder sb = new System.Text.StringBuilder(64);
            sb.Append("mixed:");
            if (settings.SpeciesPool != null)
            {
                for (int i = 0; i < settings.SpeciesPool.Count; i++)
                {
                    sb.Append(settings.SpeciesPool[i]);
                    sb.Append(',');
                }
            }
            return sb.ToString();
        }

        /// <summary>把 FishRecord 里的个性 / 偏好设置同步到现有鱼。</summary>
        public void ApplyTraits(Settings settings)
        {
            _settings = settings;
            FishStocking.ApplyTraits(Fish, settings);
        }

        public void SetSpecies(string speciesId)
        {
            // 混养模式下鱼种由放养分配决定，这里不能统一覆盖
            if (_settings != null && _settings.MixedSpecies) return;
            SpeciesDef spec = Species.ById(speciesId);
            for (int i = 0; i < Fish.Count; i++)
            {
                Fish[i].SetSpecies(spec);
            }
        }

        public void ClearFood()
        {
            for (int i = 0; i < Food.Count; i++) Food[i].Dead = true;
        }

        public void Reset()
        {
            Fish.Clear();
            Food.Clear();
            Particles.Clear();
        }

        // ------------------------------------------------------------------
        // 更新
        // ------------------------------------------------------------------

        public void Update(float dt, Settings settings, Vec2 cursor, bool cursorInWater,
            float cursorIdle, float idleTime, bool frozen)
        {
            FishContext ctx = _ctx;
            ctx.World = World;
            ctx.Fish = Fish;
            ctx.Food = Food;
            ctx.Particles = Particles;
            ctx.Cursor = cursor;
            ctx.CursorInWater = cursorInWater;
            ctx.CursorIdle = cursorIdle;
            ctx.IdleTime = idleTime;
            ctx.CuriousEnabled = settings.Curious;
            ctx.SpeedScale = (float)settings.SpeedScale;

            if (dt > 0.05f) dt = 0.05f;

            RefreshDisplayFilter(settings);
            UpdateRoamAnchor(dt);
            ctx.RoamCenter = _roamCenter;

            if (!frozen)
            {
                // 群游 + 碰撞 + 单鱼 AI 都走同一条路径，保证生产与自检行为一致
                Flock.Step(Fish, ctx, dt);
                PatrolOuterEdges(dt);

                // 空屏补给：某块活动屏一条鱼都没有时，把最近的一条鱼的目标指过去。
                // 取消/重新勾选屏幕、或整群恰好游走之后，用户很快就能看到有鱼游回来。
                _occupancyTimer += dt;
                if (_occupancyTimer >= 2.5f)
                {
                    _occupancyTimer = 0f;
                    EnsureScreenOccupancy();
                }

                // 最后一道兜底：碰撞互推 / 显示器切换后的插值都可能把鱼挤出水域，
                // 这里逐帧收回，保证"任何一帧都不会有鱼停在桌面上"。
                for (int i = 0; i < Fish.Count; i++)
                {
                    Fish fish = Fish[i];
                    if (fish.State == FishState.Held) continue;
                    if (World.IsWater(fish.Pos, fish.BodyRadius)) continue;
                    fish.Pos = World.NearestWater(fish.Pos, fish.BodyRadius + 2f);
                }

                for (int i = Food.Count - 1; i >= 0; i--)
                {
                    Food f = Food[i];
                    f.Update(dt);
                    if (f.Dead)
                    {
                        RecordGoneDecor(f.LastBounds);
                        Food.RemoveAt(i);
                    }
                }
            }

            Particles.Update(dt);
        }

        public Food AddFood(Vec2 at)
        {
            Food f = Sim.Food.Create(at, World);
            Food.Add(f);
            if (Food.Count > MaxFood)
            {
                RecordGoneDecor(Food[0].LastBounds);
                Food.RemoveAt(0);
            }
            return f;
        }

        /// <summary>装饰实体被移除时记下它最后一次占用的矩形，交给装饰层擦除（否则会留残影）。</summary>
        private void RecordGoneDecor(RectangleF bounds)
        {
            if (bounds.Width <= 0f || bounds.Height <= 0f) return;
            if (_decorGone.Count >= 16) _decorGone.RemoveAt(0);
            _decorGone.Add(bounds);
        }

        // ------------------------------------------------------------------
        // 命中测试
        // ------------------------------------------------------------------

        public void HitTest(Vec2 p, HitResult result)
        {
            result.Kind = HitKind.None;
            result.Fish = null;
            result.Food = null;

            // 鱼：优先取最近的（视觉上更好抓）
            Fish best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < Fish.Count; i++)
            {
                Fish f = Fish[i];
                if (!f.HitTest(p)) continue;
                float d = f.Pos.DistanceSqTo(p);
                if (d < bestD)
                {
                    bestD = d;
                    best = f;
                }
            }
            if (best != null)
            {
                result.Kind = HitKind.Fish;
                result.Fish = best;
                return;
            }

            for (int i = 0; i < Food.Count; i++)
            {
                if (Food[i].HitTest(p))
                {
                    result.Kind = HitKind.Food;
                    result.Food = Food[i];
                    return;
                }
            }
        }

        // ------------------------------------------------------------------
        // 脏矩形
        // ------------------------------------------------------------------

        /// <summary>收集本帧需要重绘的世界坐标矩形，并顺手更新各实体的 LastBounds。</summary>
        public void CollectDirty(List<Rectangle> outRects, int maxRects)
        {
            outRects.Clear();

            // 鱼多时适度放宽脏矩形个数：过少会合并成大片、反而多 blit，过多又增加 Present 次数
            int budget = maxRects;
            if (Fish.Count > 24)
            {
                budget = maxRects + Math.Min(10, Fish.Count / 10);
            }

            for (int i = 0; i < Fish.Count; i++)
            {
                Fish f = Fish[i];
                RectangleF cur = f.BoundsF();
                RectangleF last = f.LastBounds;
                f.LastBounds = cur;
                if (NearlySameBounds(last, cur)) continue;   // 静止：不必再产生脏矩形
                AddMerged(outRects, Rectangle.Round(Union(last, cur)), budget);
            }

            // 鱼食/粒子/名牌/提示都画在装饰层，交互层只画鱼，所以这里不再收集它们。
        }

        /// <summary>
        /// 装饰层（水光/鱼食/粒子/名牌/提示/投喂光标）的脏矩形收集。
        /// 与鱼的位置无关：鱼在游动时装饰层不需要重绘，这是 CPU 占用下来的关键。
        /// </summary>
        public void CollectDecorDirty(List<Rectangle> outRects, int maxRects)
        {
            outRects.Clear();
            int budget = maxRects;

            for (int i = 0; i < _decorGone.Count; i++)
            {
                AddMerged(outRects, Rectangle.Round(_decorGone[i]), budget);
            }
            _decorGone.Clear();

            for (int i = 0; i < Food.Count; i++)
            {
                Food f = Food[i];
                RectangleF cur = f.BoundsF();
                RectangleF last = f.LastBounds;
                f.LastBounds = cur;
                if (NearlySameBounds(last, cur)) continue;
                AddMerged(outRects, Rectangle.Round(Union(last, cur)), budget);
            }

            if (Particles.Count > 0)
            {
                RectangleF pr = ParticleBounds();
                RectangleF uni = Union(_lastDecorParticles, pr);
                _lastDecorParticles = pr;
                if (uni.Width > 0f && uni.Height > 0f)
                {
                    Rectangle r = Rectangle.Round(uni);
                    r.Inflate(4, 4);
                    AddMerged(outRects, r, budget);
                }
            }
            else if (_lastDecorParticles.Width > 0f)
            {
                AddMerged(outRects, Rectangle.Round(_lastDecorParticles), budget);
                _lastDecorParticles = RectangleF.Empty;
            }
        }

        /// <summary>包围盒近似相等视为静止；空的 LastBounds（首次）永远不算静止，必须产生脏矩形。</summary>
        private static bool NearlySameBounds(RectangleF last, RectangleF cur)
        {
            if (last.Width <= 0f || last.Height <= 0f) return false;
            const float eps = 0.5f;
            return Math.Abs(last.Left - cur.Left) < eps
                && Math.Abs(last.Top - cur.Top) < eps
                && Math.Abs(last.Right - cur.Right) < eps
                && Math.Abs(last.Bottom - cur.Bottom) < eps;
        }

        private RectangleF ParticleBounds()
        {
            float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
            List<Particle> items = Particles.Items;
            for (int i = 0; i < items.Count; i++)
            {
                Particle p = items[i];
                float s = p.Size + 6f;
                if (p.Pos.X - s < l) l = p.Pos.X - s;
                if (p.Pos.Y - s < t) t = p.Pos.Y - s;
                if (p.Pos.X + s > r) r = p.Pos.X + s;
                if (p.Pos.Y + s > b) b = p.Pos.Y + s;
            }
            if (l > r || t > b) return RectangleF.Empty;
            return RectangleF.FromLTRB(l, t, r, b);
        }

        private static RectangleF Union(RectangleF a, RectangleF b)
        {
            if (a.Width <= 0f || a.Height <= 0f) return b;
            if (b.Width <= 0f || b.Height <= 0f) return a;
            float l = Math.Min(a.Left, b.Left);
            float t = Math.Min(a.Top, b.Top);
            float r = Math.Max(a.Right, b.Right);
            float bo = Math.Max(a.Bottom, b.Bottom);
            return RectangleF.FromLTRB(l, t, r, bo);
        }

        private static void AddMerged(List<Rectangle> rects, Rectangle r, int maxRects)
        {
            if (r.Width <= 0 || r.Height <= 0) return;

            for (int i = 0; i < rects.Count; i++)
            {
                if (rects[i].IntersectsWith(r))
                {
                    rects[i] = Rectangle.Union(rects[i], r);
                    // 合并后可能又和别的相交，做一次收敛
                    bool changed = true;
                    while (changed)
                    {
                        changed = false;
                        for (int j = rects.Count - 1; j >= 0; j--)
                        {
                            if (j == i) continue;
                            if (rects[j].IntersectsWith(rects[i]))
                            {
                                rects[i] = Rectangle.Union(rects[i], rects[j]);
                                rects.RemoveAt(j);
                                if (j < i) i--;
                                changed = true;
                            }
                        }
                    }
                    return;
                }
            }

            if (rects.Count >= maxRects)
            {
                // 超出上限：并到最大的那块里，避免每帧几十次 blit
                int biggest = 0;
                for (int i = 1; i < rects.Count; i++)
                {
                    if (rects[i].Width * rects[i].Height > rects[biggest].Width * rects[biggest].Height)
                        biggest = i;
                }
                rects[biggest] = Rectangle.Union(rects[biggest], r);
                return;
            }

            rects.Add(r);
        }

        // ------------------------------------------------------------------
        // 绘制
        // ------------------------------------------------------------------

        /// <summary>只画鱼。鱼是"可点"的实体，画在交互层（交互层像素非透明处才接收点击）。</summary>
        public void DrawFish(Graphics g, Art.Painter p, Rectangle view, float globalAlpha,
            Fish hovered, Fish dragged)
        {
            // 远景先画
            _drawOrder.Clear();
            for (int i = 0; i < Fish.Count; i++) _drawOrder.Add(Fish[i]);
            _drawOrder.Sort(CompareDepth);

            for (int i = 0; i < _drawOrder.Count; i++)
            {
                Fish f = _drawOrder[i];
                if (!f.BoundsF().IntersectsWith(view)) continue;
                bool hl = (f == hovered) || (f == dragged);
                Art.FishArt.Draw(g, p, f, globalAlpha, hl);
            }
        }

        /// <summary>只画装饰物（鱼食、粒子）。装饰物不可点，画在永久穿透的装饰层。</summary>
        public void DrawDecor(Graphics g, Art.Painter p, float globalAlpha)
        {
            for (int i = 0; i < Food.Count; i++)
            {
                Art.EntityArt.DrawFood(g, p, Food[i], globalAlpha);
            }

            Art.EntityArt.DrawParticles(g, p, Particles.Items, globalAlpha);
        }

        private static int CompareDepth(Fish a, Fish b)
        {
            if (a.Depth < b.Depth) return -1;
            if (a.Depth > b.Depth) return 1;
            return 0;
        }
    }
}
