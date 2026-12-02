using System;
using System.Collections.Generic;
using System.Drawing;
using CyberFish.Core;
using CyberFish.Native;

namespace CyberFish.Sim
{
    internal enum FishState
    {
        Cruise,
        Curious,
        Seek,
        Eat,
        Sated,
        Pet,
        Held,
        Startled,
        Doze
    }

    /// <summary>
    /// 一帧内共享的模拟上下文。Flock / Aquarium / 自检程序都通过它喂给鱼。
    /// </summary>
    internal class FishContext
    {
        public World World;
        public List<Fish> Fish;
        public List<Food> Food;
        public ParticleSystem Particles;
        public Vec2 Cursor;
        public bool CursorInWater;
        public float CursorIdle;
        public float IdleTime;
        public bool CuriousEnabled = true;
        public float SpeedScale = 1f;
        public Random Rand = Rng.Shared;
        /// <summary>整群共同的巡游锚点：鱼的目标点多数围绕它，锚点会慢慢游遍整个桌面，
        /// 于是鱼群整体既保持"在一起"又能到达每块屏的边缘（v3.7.2）。</summary>
        public Vec2 RoamCenter;
    }

    /// <summary>
    /// 一条鱼。状态机：Cruise → Curious / Seek / Eat / Sated / Pet / Startled / Doze。
    /// 新增：个性（Personality）、游动偏好（MovementCode）、深度偏好（DepthCode）、
    /// 区域偏好（ZoneCode）、群游倾向（Schooling），以及每帧由 Flock 写入的群游累计量。
    /// </summary>
    internal class Fish
    {
        // ---------------- 身份 ----------------
        public SpeciesDef Spec;
        public string Name = "鱼";
        public string HomeDisplay = "";
        public int HomeDisplayIndex;

        // ---------------- 运动状态 ----------------
        public Vec2 Pos;
        public float Angle;
        public float Speed;
        public float Depth = 0.6f;
        public float DepthTarget = 0.6f;

        // ---------------- 状态机 ----------------
        public FishState State = FishState.Cruise;
        public float StateTime;
        public float StateDuration;

        // ---------------- 摆尾 / 动画 ----------------
        public float TailPhase;
        public float TailAmp = 1f;
        public float SwayPhase;
        public float Facing = 1f;
        public float Tilt;

        // ---------------- 拟真状态 ----------------
        public float Satiety = 1f;
        public float Affinity;
        public float MouthOpen;
        public float PetGlow;
        public float EyeX;
        public float EyeY;
        public float BlinkPhase = 1f;
        public float BlinkTimer = 3f;
        public float ExclaimTimer;
        public float BubbleTimer = 2f;
        public float ScanPhase;
        public float Inflate;

        // ---------------- 目标 / 交互 ----------------
        public float WanderTimer;
        public Vec2 WanderTarget;
        public float CuriousCooldown;
        public Food TargetFood;
        public Vec2 FeedPoint;
        public Vec2 FleeDir;
        public Vec2 PetPoint;
        public float OrbitSign = 1f;
        public Vec2 DragVel;
        /// <summary>释放拖拽后残留的抛掷速度（px/s），由 Move 逐帧消耗。</summary>
        public Vec2 ThrowVel;
        public bool Follow;
        public RectangleF LastBounds;

        // ---------------- 个性 / 偏好 ----------------
        public string Personality = "gentle";
        public string MovementPref = "";
        public string DepthPref = "";
        public string ZonePref = "";
        public bool Schooling = true;
        public float ColorShift;

        public int MovementCode;   // 0=随种 1=悠闲 2=活跃 3=爱冲刺 4=贴边巡游
        public int DepthCode;      // 0=自由 1=水面 2=中层 3=底层
        public int ZoneCode;       // 0=自由 1=左侧 2=中间 3=右侧

        public float PreferredDepth = 0.55f;
        public float DepthLean = 0.5f;
        public float ZoneLean;

        // 个性派生出的行为系数（RecomputeTraits 计算）
        public float TraitSpeed = 1f;
        public float TraitTurn = 1f;
        public float TraitCuriosity = 1f;
        public float TraitFear = 1f;
        public float TraitDash = 1f;
        public float TraitSchool = 1f;
        public float TraitSocial = 1f;
        public float TraitSway = 1f;

        // ---------------- 冲刺事件（个性驱动） ----------------
        public float DashTime;
        public float DartCooldown;

        // ---------------- 群游累计量（每帧由 Flock.Compute 写入） ----------------
        public Vec2 FlockSep;
        public Vec2 FlockAli;
        public Vec2 FlockCoh;
        public float FlockAliWeight;
        public float FlockCohWeight;
        public int FlockSameCount;
        public int FlockNeighborCount;
        public bool PushedByCollision;

        private bool _personalitySet;

        private static readonly string[] Personalities = { "bold", "shy", "curious", "lazy", "aggressive", "gentle" };

        // ================= 只读属性 =================

        /// <summary>身体半径（体长的一半，随深度缩放）。碰撞 / 群游 / 水域约束都用它。</summary>
        public float BodyRadius
        {
            get
            {
                if (Spec == null) return 24f;
                return Spec.ScaledLength(Depth) * 0.5f;
            }
        }

        /// <summary>旧接口别名。</summary>
        public float Radius
        {
            get { return BodyRadius; }
        }

        public float EatRadius
        {
            get { return BodyRadius * 1.3f + (Spec != null ? Spec.EatRadiusBonus : 8f); }
        }

        public float RenderAlpha
        {
            get { return 0.58f + Depth * 0.42f; }
        }

        /// <summary>
        /// 侧视鱼的视觉俯仰上限。不能按 Angle 全角度旋转，否则向左游时整条鱼会倒立。
        /// </summary>
        public const float MaxVisualPitch = 0.55f;

        private const float VisualPitchScale = 0.45f;

        /// <summary>
        /// 把模拟朝向映射成侧视鱼的俯仰角：只抬头/低头，不翻背。
        /// </summary>
        public static float VisualPitchFor(float angle, bool dash, bool startled)
        {
            float pitch = Mathf.Sin(angle) * VisualPitchScale;
            if (startled) pitch *= 0.4f;
            else if (dash) pitch *= 1.3f;
            return Mathf.Clamp(pitch, -MaxVisualPitch, MaxVisualPitch);
        }

        public string StateLabel
        {
            get
            {
                switch (State)
                {
                    case FishState.Curious: return "好奇";
                    case FishState.Seek: return "觅食";
                    case FishState.Eat: return "进食";
                    case FishState.Sated: return "吃饱了";
                    case FishState.Pet: return "被抚摸";
                    case FishState.Held: return "被拎起";
                    case FishState.Startled: return "受惊";
                    case FishState.Doze: return "发呆";
                    default: return "游动";
                }
            }
        }

        public string MoodLabel
        {
            get
            {
                if (Affinity > 0.66f) return "亲近";
                if (Satiety < 0.3f) return "饿了";
                if (PetGlow > 0.5f) return "开心";
                if (State == FishState.Doze) return "发呆";
                return "悠闲";
            }
        }

        // ================= 初始化 / 属性 =================

        public void Init(SpeciesDef spec, string name, World world, Random rng)
        {
            Spec = spec;
            Name = name;
            State = FishState.Cruise;
            StateTime = 0f;
            StateDuration = 2.5f;
            Satiety = 0.55f + (float)rng.NextDouble() * 0.45f;
            Affinity = 0f;
            MouthOpen = 0f;
            PetGlow = 0f;
            ExclaimTimer = 0f;
            BubbleTimer = 1.5f + (float)rng.NextDouble() * 3f;
            Depth = 0.35f + (float)rng.NextDouble() * 0.4f;
            DepthLean = (float)rng.NextDouble();
            ZoneLean = (float)rng.NextDouble() * 2f - 1f;
            DepthTarget = Depth;
            Pos = world != null ? world.RandomPoint(rng, spec.BodyLength * 0.7f) : new Vec2(400f, 300f);
            Angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            Speed = spec.CruiseSpeed;
            WanderTarget = Pos;
            WanderTimer = (float)rng.NextDouble() * 3f;
            SwayPhase = (float)rng.NextDouble() * Mathf.TWO_PI;
            TailPhase = (float)rng.NextDouble() * Mathf.TWO_PI;
            BlinkPhase = 1f;
            BlinkTimer = 1.5f + (float)rng.NextDouble() * 5f;
            Facing = 1f;
            Tilt = 0f;
            Inflate = 0f;
            ScanPhase = (float)rng.NextDouble() * Mathf.TWO_PI;
            CuriousCooldown = 2f + (float)rng.NextDouble() * 6f;
            DashTime = 0f;
            DartCooldown = 2f + (float)rng.NextDouble() * 8f;
            TargetFood = null;
            FeedPoint = Pos;
            FleeDir = Vec2.Zero;
            PetPoint = Pos;
            DragVel = Vec2.Zero;
            ThrowVel = Vec2.Zero;
            Follow = false;
            PushedByCollision = false;
            OrbitSign = rng.NextDouble() < 0.5 ? -1f : 1f;
            LastBounds = RectangleF.Empty;
            ClearFlock();

            // 个性：六成随鱼种，四成随机换一种，让同一个鱼种也有个体差异
            Personality = spec != null ? spec.DefaultPersonality : "gentle";
            if (rng.NextDouble() < 0.4) Personality = Personalities[rng.Next(Personalities.Length)];
            _personalitySet = false;
            MovementPref = "";
            MovementCode = 0;
            DepthPref = "";
            DepthCode = 0;
            ZonePref = "";
            ZoneCode = 0;
            Schooling = true;
            ColorShift = 0f;
            RecomputeTraits();
        }

        public void SetSpecies(SpeciesDef spec)
        {
            if (spec == null || spec == Spec) return;
            Spec = spec;
            Speed = spec.CruiseSpeed;
            TailAmp = 1f;
            RecomputeTraits();
            DepthTarget = PreferredDepth;
        }

        /// <summary>
        /// 从持久化的 FishRecord 恢复个性 / 偏好。空字符串表示“随种 / 自由”。
        /// </summary>
        public void ApplyTraits(FishRecord rec)
        {
            if (rec == null) return;

            ColorShift = Mathf.Clamp(rec.ColorShift, -1f, 1f);

            if (!string.IsNullOrEmpty(rec.Personality))
            {
                Personality = rec.Personality;
                _personalitySet = true;
            }
            else if (_personalitySet)
            {
                Personality = Spec != null ? Spec.DefaultPersonality : "gentle";
                _personalitySet = false;
            }

            MovementPref = rec.Movement;
            MovementCode = OptionCode(Settings.MovementIds, rec.Movement);
            DepthPref = rec.Depth;
            DepthCode = OptionCode(Settings.DepthIds, rec.Depth);
            ZonePref = rec.Zone;
            ZoneCode = OptionCode(Settings.ZoneIds, rec.Zone);
            Schooling = rec.Schooling;

            if (!string.IsNullOrEmpty(rec.Name)) Name = Settings.TrimName(rec.Name);

            RecomputeTraits();
            DepthTarget = PreferredDepth;
        }

        /// <summary>根据 Personality / MovementCode / Schooling 重算行为系数。</summary>
        public void RecomputeTraits()
        {
            float sp = 1f;
            float turn = 1f;
            float cur = 1f;
            float fear = 1f;
            float dash = 1f;
            float school = 1f;
            float social = 1f;
            float sway = 1f;

            if (Personality == "bold")
            {
                sp *= 1.10f; cur *= 1.20f; fear *= 0.62f; dash *= 1.25f;
            }
            else if (Personality == "shy")
            {
                turn *= 1.25f; cur *= 0.62f; fear *= 1.55f; social *= 1.15f;
            }
            else if (Personality == "curious")
            {
                cur *= 1.75f; turn *= 1.10f;
            }
            else if (Personality == "lazy")
            {
                sp *= 0.78f; turn *= 0.82f; cur *= 0.70f; dash *= 0.45f;
            }
            else if (Personality == "aggressive")
            {
                sp *= 1.16f; turn *= 1.12f; fear *= 0.72f; dash *= 1.45f; social *= 0.82f;
            }
            else
            {
                sp *= 0.95f; turn *= 1.05f; fear *= 1.10f; school *= 1.10f;
            }

            switch (MovementCode)
            {
                case 1: sp *= 0.82f; turn *= 0.85f; dash *= 0.35f; break;   // 悠闲
                case 2: sp *= 1.22f; dash *= 1.20f; break;                  // 活跃
                case 3: turn *= 1.45f; dash *= 2.20f; sway *= 1.25f; break; // 爱冲刺
                case 4: sp *= 0.92f; break;                                 // 贴边巡游
            }

            if (!Schooling) school *= 0.15f;

            float depth;
            if (DepthCode == 1) depth = 0.74f;
            else if (DepthCode == 2) depth = 0.52f;
            else if (DepthCode == 3) depth = 0.30f;
            else depth = Mathf.Lerp(0.25f, 0.78f, DepthLean);
            PreferredDepth = depth;

            TraitSpeed = sp;
            TraitTurn = turn;
            TraitCuriosity = cur;
            TraitFear = fear;
            TraitDash = dash;
            TraitSchool = school;
            TraitSocial = social;
            TraitSway = sway;
        }

        private static int OptionCode(string[] ids, string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == value) return i;
            }
            return 0;
        }

        /// <summary>实际生效的游动偏好：0 表示跟随鱼种默认行为。</summary>
        public int EffectiveMovement()
        {
            if (MovementCode != 0) return MovementCode;
            if (Spec == null) return 1;
            switch (Spec.Behavior)
            {
                case FishBehavior.School: return 2;
                case FishBehavior.Dash: return 3;
                default: return 1;
            }
        }

        public DisplayInfo HomeInfo(World world)
        {
            if (world == null) return null;
            return world.GetActive(HomeDisplay, HomeDisplayIndex);
        }

        public void ClearFlock()
        {
            FlockSep = Vec2.Zero;
            FlockAli = Vec2.Zero;
            FlockCoh = Vec2.Zero;
            FlockAliWeight = 0f;
            FlockCohWeight = 0f;
            FlockSameCount = 0;
            FlockNeighborCount = 0;
        }

        // ================= 交互事件 =================

        private void Enter(FishState state, float duration)
        {
            // 离开 Seek 就清目标，避免状态被打断后 TargetFood 悬空、鱼再也不自主觅食。
            // 这里只清理目标生命周期，不做优先级门控，内部状态的自然流转照常进行。
            if (State == FishState.Seek && state != FishState.Seek) TargetFood = null;
            State = state;
            StateTime = 0f;
            StateDuration = duration;
        }

        /// <summary>
        /// 外部事件能否打断当前状态：优先级严格大于当前状态才允许，同级或更低拒绝。
        /// 特例：Sated 视为与 Pet 同级（吃饱是抚摸的自然后续），吃饱时不被抚摸拽回 Pet。
        /// </summary>
        public bool CanExternalInterrupt(FishState incoming)
        {
            if (incoming == FishState.Pet && State == FishState.Sated) return false;
            return StatePriority(incoming) > StatePriority(State);
        }

        private static int StatePriority(FishState state)
        {
            switch (state)
            {
                case FishState.Held: return 100;
                case FishState.Eat: return 90;
                case FishState.Startled: return 80;
                case FishState.Pet: return 70;
                case FishState.Sated: return 60;
                case FishState.Curious: return 50;
                case FishState.Seek: return 40;
                case FishState.Cruise: return 20;
                case FishState.Doze: return 10;
                default: return 0;
            }
        }

        public void Pet(Vec2 at)
        {
            // 被拒绝时保持当前状态：不加亲密度、不弹提示、不改状态。
            if (!CanExternalInterrupt(FishState.Pet)) return;
            PetPoint = at;
            PetGlow = 1f;
            Affinity = Mathf.Clamp01(Affinity + 0.2f);
            ExclaimTimer = 0.6f;
            Enter(FishState.Pet, 1.5f);
        }

        public void Startle(Vec2 threat)
        {
            // Eat(90)/Held(100) 不受惊吓打断；Sated/Pet/Seek/Curious/Cruise/Doze 可打断。
            if (!CanExternalInterrupt(FishState.Startled)) return;
            Vec2 away = Pos - threat;
            if (away.LengthSq < 1f) away = Vec2.FromAngle((float)(Rng.Shared.NextDouble() * Math.PI * 2.0));
            FleeDir = away.Normalized;
            ExclaimTimer = 0.5f;
            Enter(FishState.Startled, 1.15f * (0.7f + TraitFear * 0.45f));
            DepthTarget = Mathf.Clamp01(Depth + 0.18f + TraitFear * 0.12f);
        }

        public void FeedAt(Vec2 at)
        {
            if (Satiety > 0.97f) return;
            // 投喂的优先级独立于 Seek 状态本身：Curious / Pet / Cruise / Doze 可以转去觅食，
            // 但正在吃、吃饱、受惊、被拎着时不能被抢走。
            if (!CanFeedNow()) return;
            TargetFood = null;
            FeedPoint = at;
            Enter(FishState.Seek, 6f);
        }

        private bool CanFeedNow()
        {
            return State != FishState.Eat
                && State != FishState.Sated
                && State != FishState.Startled
                && State != FishState.Held;
        }

        public void Grab()
        {
            // Held 是最高优先级；已经 Held 时同级拒绝，其余状态都可抓起。
            if (!CanExternalInterrupt(FishState.Held)) return;
            Enter(FishState.Held, 999f);
            TargetFood = null;
            ThrowVel = Vec2.Zero;
            DragVel = Vec2.Zero;
            DepthTarget = 1f;   // 拎到近景，App 无需再写 DepthTarget
        }

        public void Release()
        {
            if (State != FishState.Held) return;
            ThrowVel = DragVel;
            if (ThrowVel.LengthSq > 1200f * 1200f) ThrowVel = ThrowVel.Normalized * 1200f;
            DragVel = Vec2.Zero;
            Enter(FishState.Cruise, 2.4f);
            DepthTarget = PreferredDepth;
            WanderTimer = 0f;
        }

        /// <summary>
        /// 拖拽跟随：帧率无关的指数逼近把鱼拉向目标，并记录本帧速度供释放抛掷。
        /// </summary>
        public void DragTo(Vec2 target, float dt)
        {
            if (dt <= 0f) return;
            Vec2 prev = Pos;
            Pos = Vec2.Lerp(Pos, target, Mathf.Damp(18f, dt));

            Vec2 vel = (Pos - prev) / dt;
            if (vel.LengthSq > 1200f * 1200f) vel = vel.Normalized * 1200f;
            DragVel = vel;

            if (vel.LengthSq > 9f)
            {
                float want = (float)Math.Atan2(vel.Y, vel.X);
                float diff = Mathf.WrapAngle(want - Angle);
                Angle = Mathf.WrapAngle(Angle + diff * Mathf.Damp(7f, dt));
            }
        }

        // ================= 每帧更新 =================

        public void Update(float dt, FishContext ctx)
        {
            if (dt <= 0f) return;
            if (dt > 0.1f) dt = 0.1f;

            StateTime += dt;
            if (CuriousCooldown > 0f) CuriousCooldown -= dt;
            if (DartCooldown > 0f) DartCooldown -= dt;
            if (DashTime > 0f) DashTime -= dt;
            Satiety = Mathf.Clamp01(Satiety - dt * 0.011f);
            Depth = Mathf.Lerp(Depth, DepthTarget, Mathf.Damp(1.2f, dt));

            Think(dt, ctx);

            if (State == FishState.Held)
            {
                Animate(dt, ctx);
                return;
            }

            Vec2 dir;
            float targetSpeed;
            Desired(dt, ctx, out dir, out targetSpeed);
            Steer(dir, targetSpeed, dt);
            Move(dt);
            Constrain(dt, ctx);
            Animate(dt, ctx);
        }

        // ---------------- 状态机 ----------------

        private void Think(float dt, FishContext ctx)
        {
            Affinity = Mathf.Clamp01(Affinity - dt * 0.012f);
            if (ExclaimTimer > 0f) ExclaimTimer -= dt;

            Random rng = ctx.Rand != null ? ctx.Rand : Rng.Shared;

            switch (State)
            {
                case FishState.Held:
                    return;

                case FishState.Startled:
                    if (StateTime > StateDuration)
                    {
                        Enter(FishState.Cruise, 2.4f);
                        DepthTarget = PreferredDepth;
                    }
                    return;

                case FishState.Pet:
                    if (StateTime > StateDuration)
                    {
                        Enter(FishState.Sated, 2.6f);
                        DepthTarget = PreferredDepth;
                    }
                    return;

                case FishState.Sated:
                    if (StateTime > StateDuration) Enter(FishState.Cruise, 2.8f);
                    return;

                case FishState.Doze:
                    if (StateTime > StateDuration) Enter(FishState.Cruise, 2.6f);
                    return;

                case FishState.Curious:
                    if (StateTime > StateDuration) Enter(FishState.Cruise, 2.4f);
                    return;

                case FishState.Seek:
                    {
                        Vec2 tp = TargetFood != null ? TargetFood.Pos : FeedPoint;
                        bool arrived = Pos.DistanceSqTo(tp) < EatRadius * EatRadius;
                        if (TargetFood != null && (TargetFood.Dead || arrived)) arrived = true;
                        if (TargetFood != null && TargetFood.Dead)
                        {
                            Enter(FishState.Cruise, 2.4f);
                            return;
                        }
                        if (arrived && TargetFood != null)
                        {
                            TargetFood.Dead = true;
                            Satiety = Mathf.Clamp01(Satiety + 0.55f);
                            Affinity = Mathf.Clamp01(Affinity + 0.3f);
                            if (ctx.Particles != null)
                            {
                                ctx.Particles.Crumbs(TargetFood.Pos, 4, Theme.Amber);
                                ctx.Particles.Hearts(Pos, 1, Theme.Magenta);
                            }
                            Enter(FishState.Eat, 1.1f);
                            return;
                        }
                        if (arrived)
                        {
                            Satiety = Mathf.Clamp01(Satiety + 0.5f);
                            Affinity = Mathf.Clamp01(Affinity + 0.25f);
                            if (ctx.Particles != null) ctx.Particles.Crumbs(FeedPoint, 5, Theme.Amber);
                            Enter(FishState.Eat, 1.2f);
                            return;
                        }
                        if (StateTime > StateDuration)
                        {
                            Enter(FishState.Cruise, 2.4f);
                        }
                        return;
                    }

                case FishState.Eat:
                    if (StateTime > StateDuration) Enter(FishState.Sated, 3.6f);
                    return;
            }

            // ---------------- Cruise ----------------
            DepthTarget = Mathf.Lerp(DepthTarget, PreferredDepth, Mathf.Damp(0.8f, dt));

            // 饿了就找最近的食物
            if (Satiety < 0.42f && TargetFood == null)
            {
                Food food = NearestFood(ctx, 460f);
                if (food != null && rng.NextDouble() < dt * 1.6f)
                {
                    TargetFood = food;
                    Enter(FishState.Seek, 8f);
                    return;
                }
            }

            // 发呆（慵懒 / 害羞更容易）
            if (State == FishState.Cruise && StateDuration > 0f && StateTime > 2.5f)
            {
                float dozeRate = 0.004f;
                if (Personality == "lazy") dozeRate *= 3.2f;
                else if (Personality == "shy") dozeRate *= 1.7f;
                else if (Personality == "bold") dozeRate *= 0.25f;
                else if (Personality == "curious") dozeRate *= 0.35f;
                if (!ctx.CursorInWater || Personality == "lazy")
                {
                    if (rng.NextDouble() < dozeRate * dt)
                    {
                        Enter(FishState.Doze, 4f + (float)rng.NextDouble() * 6f);
                        DepthTarget = Mathf.Clamp01(Depth - 0.12f);
                        return;
                    }
                }
            }

            // 好奇：靠近光标 / 随机改变主意
            if (State == FishState.Cruise && ctx.CuriousEnabled && CuriousCooldown <= 0f)
            {
                float rate = 0.045f * TraitCuriosity;
                bool near = ctx.CursorInWater && Pos.DistanceSqTo(ctx.Cursor) < 380f * 380f;
                if (near) rate *= 2.4f;
                if (rng.NextDouble() < rate * dt)
                {
                    CuriousCooldown = 7f + (float)rng.NextDouble() * 12f;
                    OrbitSign = rng.NextDouble() < 0.5 ? -1f : 1f;
                    Enter(FishState.Curious, 2.2f + (float)rng.NextDouble() * 1.8f);
                    if (near && ctx.Particles != null && TraitCuriosity > 1.2f) ctx.Particles.Exclaim(Pos);
                    return;
                }
            }

            // 冲刺 / 抖动事件（爱冲刺的鱼、好斗的鱼更容易）
            if (DashTime <= 0f && DartCooldown <= 0f)
            {
                float dashRate = 0.075f * TraitDash;
                if (rng.NextDouble() < dashRate * dt)
                {
                    DashTime = 0.35f + (float)rng.NextDouble() * 0.5f;
                    DartCooldown = (4f + (float)rng.NextDouble() * 7f) / (0.6f + TraitDash * 0.4f);
                    return;
                }
            }
        }

        private Food NearestFood(FishContext ctx, float radius)
        {
            if (ctx.Food == null || ctx.Food.Count == 0) return null;
            float radSq = radius * radius;
            float bestSq = radSq;
            Food best = null;
            for (int i = 0; i < ctx.Food.Count; i++)
            {
                Food f = ctx.Food[i];
                if (f == null || f.Dead) continue;
                float d = Pos.DistanceSqTo(f.Pos);
                if (d < bestSq)
                {
                    bestSq = d;
                    best = f;
                }
            }
            return best;
        }

        // ---------------- 期望方向与速度 ----------------

        private void Desired(float dt, FishContext ctx, out Vec2 dir, out float targetSpeed)
        {
            float scale = ctx.SpeedScale > 0.01f ? ctx.SpeedScale : 1f;
            float cruise = Spec.CruiseSpeed * scale * TraitSpeed;
            if (cruise < 4f) cruise = 4f;
            dir = Vec2.FromAngle(Angle);
            targetSpeed = cruise;
            int move = EffectiveMovement();
            bool farTrip = false;
            // 长距离行程时削弱群游跟随：否则"游向边缘"的目标会被群体对齐/聚合一路带偏，
            // 鱼群整体停在中间打转（用户反馈"只会在中间靠近接缝的地方游"）。
            float legFactor = 1f;

            switch (State)
            {
                case FishState.Startled:
                    {
                        Vec2 d = FleeDir;
                        if (d.LengthSq < 0.0001f) d = Vec2.FromAngle(Angle);
                        Vec2 perp = new Vec2(-d.Y, d.X);
                        d = (d + perp * (Mathf.Sin(SwayPhase * 2.3f) * 0.16f)).Normalized;
                        dir = d;
                        targetSpeed = cruise * (1.75f + TraitFear * 0.85f);
                        break;
                    }

                case FishState.Pet:
                    {
                        Vec2 p = Pos - PetPoint;
                        float l = p.Length;
                        if (l > 1f) dir = p / l;
                        targetSpeed = cruise * 0.35f;
                        break;
                    }

                case FishState.Seek:
                    {
                        Vec2 tp = TargetFood != null ? TargetFood.Pos : FeedPoint;
                        Vec2 to = tp - Pos;
                        float d = to.Length;
                        if (d > 1f) dir = to / d;
                        targetSpeed = cruise * (d > 260f ? 1.45f : 1.05f);
                        break;
                    }

                case FishState.Eat:
                    dir = Vec2.FromAngle(Angle + Mathf.Sin(SwayPhase * 6f) * 0.22f);
                    targetSpeed = cruise * 0.08f;
                    break;

                case FishState.Sated:
                case FishState.Doze:
                    {
                        float wobble = State == FishState.Doze ? 0.16f : 0.34f;
                        dir = Vec2.FromAngle(Angle + Mathf.Sin(SwayPhase * 0.8f) * wobble);
                        targetSpeed = cruise * (State == FishState.Doze ? 0.10f : 0.32f);
                        break;
                    }

                case FishState.Curious:
                    {
                        Vec2 toCursor = ctx.Cursor - Pos;
                        float d = toCursor.Length;
                        if (ctx.CursorInWater && d > 18f)
                        {
                            Vec2 radial = toCursor / d;
                            if (d > 170f)
                            {
                                dir = radial;
                            }
                            else
                            {
                                Vec2 tangent = new Vec2(-radial.Y, radial.X) * OrbitSign;
                                dir = (radial * -0.22f + tangent).Normalized;
                            }
                            targetSpeed = cruise * 0.82f;
                        }
                        else
                        {
                            dir = Vec2.FromAngle(Angle + 0.35f);
                            targetSpeed = cruise * 0.55f;
                        }
                        break;
                    }

                default: // Cruise
                    {
                        WanderTimer -= dt;
                        // 到达半径：目标在真实边界附近时收小，让鱼真的贴到屏幕边缘再掉头，
                        // 否则会在离边缘一百多像素的地方就"算到了"，看起来永远到不了边缘。
                        float reach = 46f + Radius;
                        bool edgeTrip = false;
                        if (ctx.World != null)
                        {
                            float targetDepth;
                            Vec2 targetNormal;
                            if (ctx.World.BoundaryInfo(WanderTarget, out targetDepth, out targetNormal) && targetDepth <= 150f)
                            {
                                reach = 10f + Radius * 0.35f;
                                edgeTrip = true;
                            }
                        }
                        if (WanderTimer <= 0f || Pos.DistanceSqTo(WanderTarget) < reach * reach)
                        {
                            PickWanderTarget(ctx);
                        }
                        Vec2 to = WanderTarget - Pos;
                        float dl = to.Length;
                        if (dl > 1f) dir = to / dl;
                        else dir = Vec2.FromAngle(Angle);

                        // 远距离（跨屏）旅程：不被"区域/深度偏好"往家里拽，也不再被群游带偏，
                        // 否则鱼刚游到接缝就被拉回去，看起来就是"在边缘来回游、不能跨屏"。
                        // 只要目标点落在别的屏幕上就算远行（距离近也一样），这样跨屏一定是"有意为之"的一次行程。
                        farTrip = DashTime <= 0f && (dl > 1400f || IsOtherDisplayTarget(ctx));
                        if (!farTrip)
                        {
                            // 长距离行程里把区域/深度偏好的拉力削弱，避免"快到边缘又被拽回中部"。
                            float prefWeight = edgeTrip ? 0.10f : 0.45f;
                            Vec2 pref = PreferenceDir(ctx);
                            if (pref.LengthSq > 0.0001f) dir = (dir + pref * prefWeight).Normalized;
                        }

                        float swayFreq = 1f;
                        float swayAmp = 0.30f;
                        switch (move)
                        {
                            case 1: swayFreq = 0.70f; swayAmp = 0.22f; break;
                            case 2: swayFreq = 1.30f; swayAmp = 0.30f; break;
                            case 3: swayFreq = 2.20f; swayAmp = 0.40f; break;
                            case 4: swayFreq = 0.95f; swayAmp = 0.26f; break;
                        }
                        Vec2 perp = new Vec2(-dir.Y, dir.X);
                        dir = (dir + perp * (Mathf.Sin(SwayPhase * swayFreq) * swayAmp * TraitSway)).Normalized;
                        targetSpeed = cruise * (1f + Mathf.Sin(SwayPhase * 0.63f) * 0.05f);

                        if (DashTime > 0f)
                        {
                            targetSpeed = cruise * (1.9f + TraitDash * 0.6f);
                            Vec2 scan = Vec2.FromAngle(Angle);
                            Vec2 span = new Vec2(-scan.Y, scan.X);
                            dir = (scan + span * (Mathf.Sin(SwayPhase * 4.2f) * 0.18f)).Normalized;
                        }

                        // 去别的屏"串门"时加速赶路，让跨屏过程肉眼可见（否则一趟要走十几秒）。
                        // 同一块屏内比较长的路程（从中间游到屏幕边缘）也适度加速，避免鱼总是半路改目标、
                        // 一辈子只在屏幕中间打转（用户反馈"只会停在中间、到不了边缘"）。
                        if (farTrip)
                        {
                            float extra = 1.45f + Mathf.Clamp01((dl - 1200f) / 4000f) * 0.35f;
                            targetSpeed *= extra;
                        }
                        else if (dl > 620f || edgeTrip)
                        {
                            targetSpeed *= 1.45f;
                        }
                        legFactor = farTrip ? 0f : (edgeTrip ? 0.35f : 1f);
                        break;
                    }
            }

            // 群游：对齐 + 聚合（同种权重更高）。对齐权重明显高于漫游方向，
            // 这样群里的鱼会成片同向，而不是各游各的。
            // 注意：这里不再对"离开 Home 屏"的鱼额外施加回家力。以前那 0.85 权重的回家力
            // 会与群游/漫游互相拉扯，鱼群会长时间贴在屏幕接缝上打转（用户实测现象）。
            // 分屏铺开只靠 PickWanderTarget 的目标概率：约 45% 整块水域均匀随机、约 29% 本屏偏好点、
            // 其余是别的屏（反比加权）或贴真实边界的点。
            if (State == FishState.Cruise && !farTrip && legFactor > 0.05f && TraitSchool > 0.01f && FlockCohWeight > 0.001f)

            {
                float school = TraitSchool * legFactor;
                Vec2 center = FlockCoh / FlockCohWeight;
                Vec2 ali = FlockAli.Normalized;
                Vec2 toC = center - Pos;
                Vec2 add = ali * (1.05f * school);
                float cl = toC.Length;
                if (cl > 4f) add = add + (toC / cl) * (0.30f * school);
                if (add.LengthSq > 0.0001f)
                {
                    dir = (dir * 0.55f + add).Normalized;
                }
            }

            // 分离：任何状态都生效；被拎起的鱼会强烈推开别人
            if (FlockSep.LengthSq > 0.0001f)            {
                float w = (State == FishState.Cruise) ? 0.90f : 0.42f;
                w *= TraitSocial;
                dir = (dir + FlockSep * w).Normalized;
            }

            // 跟随光标
            if (Follow && State == FishState.Cruise && ctx.CursorInWater)
            {
                Vec2 to = ctx.Cursor - Pos;
                float d = to.Length;
                if (d > 60f) dir = (dir + (to / d) * 1.4f).Normalized;
                targetSpeed = cruise * 1.25f;
            }

            // 害羞的鱼会躲开光标
            if (State == FishState.Cruise && ctx.CursorInWater && Personality == "shy")
            {
                Vec2 away = Pos - ctx.Cursor;
                float cd = away.Length;
                if (cd > 0.5f && cd < 180f)
                {
                    float k = (1f - cd / 180f) * 0.6f * TraitFear;
                    dir = (dir + (away / cd) * k).Normalized;
                }
            }

            if (dir.LengthSq < 0.0001f) dir = Vec2.FromAngle(Angle);
        }

        private void PickWanderTarget(FishContext ctx)
        {
            World world = ctx.World;
            DisplayInfo home = HomeInfo(world);
            Random rng = ctx.Rand != null ? ctx.Rand : Rng.Shared;
            float margin = BodyRadius + 14f;
            int move = EffectiveMovement();
            double roll = rng.NextDouble();

            if (world == null)
            {
                WanderTarget = Pos;
                WanderTimer = 4f;
                return;
            }

            // 目标分布（v3.7.2）：一半多围绕"整群巡游锚点"采样（保持群游，锚点本身会缓慢
            // 游遍整个桌面），其余是全水域均匀点 / 贴真边界点 / 偏好点 / 串门点，
            // 保证每块屏的四条边都会被鱼光顾（修复"只在屏幕中间靠近接缝处游"）。
            bool multi = world.Active.Count > 1;
            Vec2 anchor = ctx.RoamCenter;
            if (move == 4 && home != null && roll < 0.30)
            {
                // 边缘巡游性格：一部分时间贴着真实边界游（优先该屏外缘）
                WanderTarget = world.EdgePoint(home, rng, margin, world.OuterSidePreference(home));
            }
            else if (roll < 0.58)
            {
                // 围绕整群巡游锚点采样：鱼群保持在一起，整体随锚点巡游整个桌面。
                // 其中约 35% 会把落点"投影到所在屏幕最近的竖直外缘"——短距离贴边行程，
                // 保证每块屏的左右边缘都会被频繁光顾（跨屏去最外侧屏的远边太慢，60 秒内到不了）。
                float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                float dist = 160f + (float)rng.NextDouble() * 520f;
                Vec2 cand = anchor + Vec2.FromAngle(ang) * dist;
                if (rng.NextDouble() < 0.35)
                {
                    DisplayInfo target = world.DisplayAt(cand);
                    if (target == null) target = world.DisplayAt(Pos);
                    if (target != null)
                    {
                        Rectangle w = target.Work;
                        float cx = w.Left + w.Width * 0.5f;
                        float ex = cand.X >= cx ? w.Right - margin : w.Left + margin;
                        cand = new Vec2(ex, cand.Y);
                    }
                }
                WanderTarget = world.NearestWater(cand, margin);
            }
            else if (roll < 0.74)
            {
                // 全水域均匀随机：覆盖锚点以外的区域
                WanderTarget = world.RandomPoint(rng, margin);
            }
            else if (home != null && roll < 0.88)
            {
                WanderTarget = world.ZonePoint(home, rng, margin, ZoneCode, DepthCode);
            }
            else if (multi)
            {
                // 串门：按"这块屏上鱼越少越优先"的加权随机挑另一块屏
                DisplayInfo other = PickOtherScreen(ctx, home);
                WanderTarget = world.ZonePoint(other != null ? other : home, rng, margin, ZoneCode, DepthCode);
            }
            else
            {
                WanderTarget = world.RandomPoint(rng, margin);
            }

            // 目标点太近会让鱼在原地绕圈，重新挑远一点的点
            int guard = 0;
            while (WanderTarget.DistanceSqTo(Pos) < 300f * 300f && guard < 4)
            {
                guard++;
                if (move == 4 && home != null) WanderTarget = world.EdgePoint(home, rng, margin, world.OuterSidePreference(home));
                else if (rng.NextDouble() < 0.5)
                {
                    float ang2 = (float)(rng.NextDouble() * Math.PI * 2.0);
                    Vec2 cand2 = anchor + Vec2.FromAngle(ang2) * (360f + (float)rng.NextDouble() * 520f);
                    WanderTarget = world.NearestWater(cand2, margin);
                }
                else WanderTarget = world.RandomPoint(rng, margin);
            }

            float baseT = 4.5f;
            switch (move)
            {
                case 1: baseT = 7.5f; break;
                case 2: baseT = 3.6f; break;
                case 3: baseT = 2.2f; break;
                case 4: baseT = 6f; break;
            }
            if (Personality == "lazy") baseT *= 1.4f;
            else if (Personality == "bold" || Personality == "curious") baseT *= 0.85f;
            WanderTimer = baseT * (0.7f + (float)rng.NextDouble() * 0.7f);

            // 目标有点远就给足赶路时间，否则还没游到目标就被重新挑点——这正是"鱼永远到不了
            // 屏幕边缘"的原因之一（计时器比路程先到）。跨屏目标再多留 1.5 倍余量。
            float triplen = WanderTarget.DistanceSqTo(Pos);
            if (triplen > 420f * 420f)
            {
                float spd = Spec.CruiseSpeed * (ctx.SpeedScale > 0.01f ? ctx.SpeedScale : 1f) * TraitSpeed;
                if (spd < 20f) spd = 20f;
                float dist = (float)Math.Sqrt(triplen);
                bool cross = IsOtherDisplayTarget(ctx);
                float need = dist / spd * (cross ? 1.6f : 1.12f) + 1.2f;
                if (WanderTimer < need) WanderTimer = need;
            }
        }

        /// <summary>
        /// 目标点是否在另一块屏幕上。跨屏行程要"坚决"：不能被 Home 屏的区域/深度偏好半路拉回来，
        /// 否则鱼会一直贴着两块屏的接缝来回打转（用户实测现象）。
        /// </summary>
        private bool IsOtherDisplayTarget(FishContext ctx)
        {
            World world = ctx.World;
            if (world == null || world.Active.Count < 2) return false;
            DisplayInfo here = world.DisplayAt(Pos);
            DisplayInfo target = world.DisplayAt(WanderTarget);
            return here != null && target != null && here != target;
        }

        /// <summary>
        /// 挑一块"别的屏幕"当串门目的地：按该屏上的鱼数做反比加权随机，鱼少的屏更容易被选中。
        /// 这样鱼群会被自然摊到每块屏幕上，而不是整群缩在一块屏里；反比加权也避免了所有鱼
        /// 同时朝同一块空屏冲过去的"钟摆"效应。
        /// </summary>
        private DisplayInfo PickOtherScreen(FishContext ctx, DisplayInfo home)
        {
            World world = ctx.World;
            if (world == null) return home;
            List<DisplayInfo> active = world.Active;
            int n = active.Count;
            if (n < 2) return home;

            int[] counts = new int[n];
            List<Fish> all = ctx.Fish;
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    Fish f = all[i];
                    for (int s = 0; s < n; s++)
                    {
                        Rectangle w = active[s].Work;
                        if (f.Pos.X >= w.Left && f.Pos.X < w.Right && f.Pos.Y >= w.Top && f.Pos.Y < w.Bottom)
                        {
                            counts[s]++;
                            break;
                        }
                    }
                }
            }

            Random rng = ctx.Rand != null ? ctx.Rand : Rng.Shared;
            float total = 0f;
            for (int s = 0; s < n; s++)
            {
                if (active[s] == home) continue;
                total += 1f / (1f + counts[s]);
            }
            if (total <= 0f) return home;

            float pick = (float)rng.NextDouble() * total;
            for (int s = 0; s < n; s++)
            {
                if (active[s] == home) continue;
                pick -= 1f / (1f + counts[s]);
                if (pick <= 0f) return active[s];
            }
            return active[(world.IndexOfDisplay(home) + 1) % n];
        }

        /// <summary>
        /// 深度 / 区域偏好的柔性牵引。让鱼即使被群游带走，也会慢慢回到自己的水层与地段。
        /// </summary>
        private Vec2 PreferenceDir(FishContext ctx)
        {
            World world = ctx.World;
            DisplayInfo home = HomeInfo(world);
            if (home == null) return Vec2.Zero;
            RectangleF r = World.InsetF(home.Work, BodyRadius + 12f);
            if (r.Width < 40f || r.Height < 40f) return Vec2.Zero;

            float px;
            float py;
            if (ZoneCode == 1) px = 0.23f;
            else if (ZoneCode == 2) px = 0.50f;
            else if (ZoneCode == 3) px = 0.77f;
            else px = 0.5f + ZoneLean * 0.24f;

            if (DepthCode == 1) py = 0.18f;
            else if (DepthCode == 2) py = 0.52f;
            else if (DepthCode == 3) py = 0.82f;
            else py = 0.5f + (DepthLean - 0.5f) * 0.36f;

            Vec2 goal = new Vec2(r.Left + r.Width * px, r.Top + r.Height * py);
            float kx = 0f;
            float ky = 0f;
            float ax = Mathf.Abs(goal.X - Pos.X);
            float ay = Mathf.Abs(goal.Y - Pos.Y);
            if (ax > 70f) kx = Mathf.Clamp((goal.X - Pos.X) / 560f, -0.3f, 0.3f);
            if (ay > 60f) ky = Mathf.Clamp((goal.Y - Pos.Y) / 520f, -0.3f, 0.3f);
            if (ZoneCode == 0) kx *= 0.35f;
            if (DepthCode == 0) ky *= 0.35f;
            return new Vec2(kx, ky);
        }

        // ---------------- 转向 / 移动 / 边界 ----------------

        private void Steer(Vec2 dir, float targetSpeed, float dt)
        {
            if (dir.LengthSq < 0.0001f) dir = Vec2.FromAngle(Angle);
            float targetAngle = (float)Math.Atan2(dir.Y, dir.X);
            float turn = Spec.MaxTurnRate * TraitTurn;
            switch (State)
            {
                case FishState.Startled: turn *= 2.2f; break;
                case FishState.Curious: turn *= 1.15f; break;
                case FishState.Doze: turn *= 0.55f; break;
            }
            if (DashTime > 0f) turn *= 1.5f;
            float diff = Mathf.WrapAngle(targetAngle - Angle);
            float maxStep = turn * dt;
            if (diff > maxStep) diff = maxStep;
            else if (diff < -maxStep) diff = -maxStep;
            Angle = Mathf.WrapAngle(Angle + diff);

            float accel = 2.4f;
            if (State == FishState.Startled) accel = 7f;
            else if (DashTime > 0f) accel = 5f;
            Speed = Mathf.Lerp(Speed, targetSpeed, Mathf.Damp(accel, dt));
            if (Speed < 0f) Speed = 0f;
        }

        private void Move(float dt)
        {
            Pos = Pos + Vec2.FromAngle(Angle) * (Speed * dt);
            if (ThrowVel.LengthSq < 0.0001f) return;
            Pos = Pos + ThrowVel * dt;
            // 指数衰减（4/s），速度足够小就归零，避免浮点尾巴长期残留。
            ThrowVel = ThrowVel * (1f - Mathf.Damp(4f, dt));
            if (ThrowVel.LengthSq < 4f) ThrowVel = Vec2.Zero;
        }

        private void Constrain(float dt, FishContext ctx)
        {
            World world = ctx.World;
            if (world == null) return;
            float margin = BodyRadius + 8f;
            float depth;
            Vec2 normal;
            if (!world.BoundaryInfo(Pos, out depth, out normal))
            {
                Vec2 p = world.NearestWater(Pos, BodyRadius);
                if (p.DistanceSqTo(Pos) > 0.25f) PushedByCollision = true;
                Pos = p;
                return;
            }
            if (depth < margin)
            {
                float deficit = margin - depth;
                Pos = Pos + normal * (deficit * 0.35f);
                Vec2 fwd = Vec2.FromAngle(Angle);
                float outward = fwd.X * normal.X + fwd.Y * normal.Y;
                if (outward < 0f)
                {
                    Vec2 blended = fwd + normal * (Mathf.Min(1.6f, deficit * 0.012f));
                    float len = blended.Length;
                    if (len > 0.001f)
                    {
                        Angle = (float)Math.Atan2(blended.Y, blended.X);
                    }
                    float cap = Spec.CruiseSpeed * ctx.SpeedScale * 1.6f;
                    if (Speed > cap) Speed = cap;
                }
            }
        }

        // ---------------- 动画 ----------------

        private void Animate(float dt, FishContext ctx)
        {
            Random rng = ctx.Rand != null ? ctx.Rand : Rng.Shared;
            float scale = ctx.SpeedScale > 0.01f ? ctx.SpeedScale : 1f;
            float cruise = Spec.CruiseSpeed * scale;
            float speedFactor = cruise > 0.01f ? Speed / cruise : 1f;
            speedFactor = Mathf.Clamp(speedFactor, 0.15f, 2.6f);

            float swayRate = 1.15f * (0.85f + TraitSpeed * 0.25f);
            if (State == FishState.Doze) swayRate *= 0.4f;
            SwayPhase += dt * swayRate;
            if (SwayPhase > Mathf.TWO_PI) SwayPhase -= Mathf.TWO_PI;

            float tailRate = Spec.TailSpeed * (0.55f + speedFactor * 0.6f);
            if (State == FishState.Held) tailRate = Spec.TailSpeed * 1.6f;
            TailPhase += dt * tailRate;
            if (TailPhase > Mathf.TWO_PI) TailPhase -= Mathf.TWO_PI;

            float ampTarget;
            if (State == FishState.Held || State == FishState.Startled) ampTarget = 1.35f;
            else if (State == FishState.Doze) ampTarget = 0.22f;
            else ampTarget = 0.72f + speedFactor * 0.4f;
            TailAmp = Mathf.Lerp(TailAmp, ampTarget * TraitSway, Mathf.Damp(6f, dt));

            float mouth = 0f;
            if (State == FishState.Eat) mouth = 0.8f + Mathf.Sin(SwayPhase * 9f) * 0.2f;
            else if (State == FishState.Curious) mouth = 0.45f;
            else if (State == FishState.Startled) mouth = 0.35f;
            else if (State == FishState.Sated) mouth = 0.15f;
            MouthOpen = Mathf.Lerp(MouthOpen, Mathf.Clamp01(mouth), Mathf.Damp(9f, dt));

            PetGlow = Mathf.Clamp01(PetGlow - dt * 0.55f);
            if (PetGlow > 0.55f) Affinity = Mathf.Clamp01(Affinity + dt * 0.6f);

            float inflateTarget = 0f;
            if (Spec != null && Spec.Id == "puffer")
            {
                if (State == FishState.Startled || State == FishState.Held) inflateTarget = 1f;
                else if (ctx.CursorInWater && Pos.DistanceSqTo(ctx.Cursor) < 130f * 130f) inflateTarget = 0.6f;
            }
            Inflate = Mathf.Lerp(Inflate, inflateTarget, Mathf.Damp(4.5f, dt));

            float cos = Mathf.Cos(Angle);
            float wantFacing = Facing;
            if (cos > 0.12f) wantFacing = 1f;
            else if (cos < -0.12f) wantFacing = -1f;
            Facing = Mathf.Lerp(Facing, wantFacing, Mathf.Damp(7f, dt));

            float tiltTarget = VisualPitchFor(Angle,
                Spec != null && Spec.Behavior == FishBehavior.Dash,
                State == FishState.Startled);
            Tilt = Mathf.Lerp(Tilt, tiltTarget, Mathf.Damp(4f, dt));

            float ex = 0f;
            float ey = 0f;
            if (ctx.CursorInWater)
            {
                Vec2 to = ctx.Cursor - Pos;
                float d = to.Length;
                if (d > 1f)
                {
                    float k = Mathf.Clamp01(1f - d / 420f);
                    ex = (to.X / d) * k;
                    ey = (to.Y / d) * k;
                }
            }
            EyeX = Mathf.Lerp(EyeX, ex, Mathf.Damp(5f, dt));
            EyeY = Mathf.Lerp(EyeY, ey, Mathf.Damp(5f, dt));

            BlinkTimer -= dt;
            if (BlinkTimer <= 0f)
            {
                BlinkTimer = 2.2f + (float)rng.NextDouble() * 4.5f;
                BlinkPhase = 0f;
            }
            BlinkPhase = Mathf.Clamp01(BlinkPhase + dt * 3.2f);
            if (ExclaimTimer > 0f) ExclaimTimer -= dt;

            BubbleTimer -= dt;
            if (BubbleTimer <= 0f)
            {
                BubbleTimer = 3.5f + (float)rng.NextDouble() * 5f;
                if (ctx.Particles != null && Depth < 0.7f)
                {
                    if (State == FishState.Eat || State == FishState.Pet)
                    {
                        ctx.Particles.Bubbles(Pos, 1, 10f);
                    }
                    else if (rng.NextDouble() < 0.35)
                    {
                        ctx.Particles.Bubbles(Pos, 1, 14f);
                    }
                }
            }

            ScanPhase += dt * (Spec != null && Spec.Behavior == FishBehavior.Dash ? 2.2f : 1.1f);
            if (ScanPhase > Mathf.TWO_PI) ScanPhase -= Mathf.TWO_PI;
        }

        // ================= 几何 / 命中 =================

        public Vec2 HeadPoint()
        {
            float len = Spec.ScaledLength(Depth);
            return Pos + Vec2.FromAngle(Angle) * (len * 0.44f);
        }

        public Vec2 TailPoint()
        {
            float len = Spec.ScaledLength(Depth);
            return Pos - Vec2.FromAngle(Angle) * (len * 0.52f);
        }

        public RectangleF BoundsF()
        {
            float r = Spec.ScaledLength(Depth) * 0.8f + 26f;
            return new RectangleF(Pos.X - r, Pos.Y - r, r * 2f, r * 2f);
        }

        public bool HitTest(Vec2 p)
        {
            Vec2 local = LocalPoint(p);
            float len = Spec.ScaledLength(Depth);
            // 命中盒收紧到"看得见的鱼身轮廓 + 几个像素"：之前 len*0.52+10 的椭圆
            // 比鱼身大一圈，导致鱼附近一片区域点不动桌面（用户反馈的核心问题之一）。
            float rx = len * 0.47f + 4f;
            float ry = Mathf.Max(Spec.BodyHeight * 0.55f, len * 0.11f) + 3f;
            float nx = local.X / rx;
            float ny = local.Y / ry;
            return nx * nx + ny * ny <= 1f;
        }

        /// <summary>把屏幕坐标点转到鱼的本地坐标（未旋转的鱼身坐标系）。命中测试与审计共用。</summary>
        internal Vec2 LocalPoint(Vec2 p)
        {
            Vec2 d = p - Pos;
            float c = Mathf.Cos(-Angle);
            float s = Mathf.Sin(-Angle);
            return new Vec2(d.X * c - d.Y * s, d.X * s + d.Y * c);
        }
    }
}
