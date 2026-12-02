using System;
using System.Collections.Generic;
using System.Drawing;
using CyberFish.Core;

namespace CyberFish.Sim
{
    internal enum ParticleKind
    {
        Heart,
        Bubble,
        Spark,
        Exclaim,
        Ring,
        Crumb
    }

    internal class Particle
    {
        public ParticleKind Kind;
        public Vec2 Pos;
        public Vec2 Vel;
        public float Life;
        public float MaxLife;
        public float Size;
        public float Rot;
        public float RotSpeed;
        public Color Color;
        public float Drag;
        public float Gravity;
        public float Seed;
        public bool Dead;

        public float T01
        {
            get { return MaxLife <= 0f ? 0f : Mathf.Clamp01(1f - Life / MaxLife); }
        }

        public float Alpha
        {
            get
            {
                float t = T01;
                if (t < 0.12f) return t / 0.12f;
                if (t > 0.7f) return Mathf.Clamp01((1f - t) / 0.3f);
                return 1f;
            }
        }
    }

    /// <summary>带对象池的粒子系统，避免每帧 GC。</summary>
    internal class ParticleSystem
    {
        private const int MaxParticles = 260;
        private readonly List<Particle> _live = new List<Particle>(MaxParticles);
        private readonly Stack<Particle> _pool = new Stack<Particle>(MaxParticles);

        public List<Particle> Items
        {
            get { return _live; }
        }

        public int Count
        {
            get { return _live.Count; }
        }

        private Particle Take()
        {
            Particle p = _pool.Count > 0 ? _pool.Pop() : new Particle();
            // 对象池复用前必须清空，否则上一类粒子的旋转/阻尼会污染新粒子。
            p.Kind = ParticleKind.Heart;
            p.Pos = Vec2.Zero;
            p.Vel = Vec2.Zero;
            p.Life = 0f;
            p.MaxLife = 0f;
            p.Size = 0f;
            p.Rot = 0f;
            p.RotSpeed = 0f;
            p.Color = Color.Transparent;
            p.Drag = 0f;
            p.Gravity = 0f;
            p.Seed = 0f;
            p.Dead = false;
            return p;
        }

        private void Spawn(Particle p)
        {
            if (_live.Count >= MaxParticles)
            {
                Particle oldest = _live[0];
                _live.RemoveAt(0);
                _pool.Push(oldest);
            }
            _live.Add(p);
        }

        public void Clear()
        {
            for (int i = 0; i < _live.Count; i++) _pool.Push(_live[i]);
            _live.Clear();
        }

        public void Update(float dt)
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                Particle p = _live[i];
                p.Life -= dt;
                if (p.Life <= 0f)
                {
                    p.Dead = true;
                    _live.RemoveAt(i);
                    _pool.Push(p);
                    continue;
                }
                if (p.Drag > 0f)
                {
                    float k = (float)Math.Exp(-p.Drag * dt);
                    p.Vel = new Vec2(p.Vel.X * k, p.Vel.Y * k);
                }
                p.Vel = new Vec2(p.Vel.X, p.Vel.Y + p.Gravity * dt);
                if (p.Kind == ParticleKind.Bubble)
                {
                    p.Seed += dt * 3.2f;
                    p.Pos = new Vec2(p.Pos.X + (float)Math.Sin(p.Seed) * 16f * dt, p.Pos.Y);
                }
                p.Pos = p.Pos + p.Vel * dt;
                p.Rot += p.RotSpeed * dt;
            }
        }

        public void Hearts(Vec2 at, int count, Color color)
        {
            Random rng = Rng.Shared;
            for (int i = 0; i < count; i++)
            {
                Particle p = Take();
                p.Kind = ParticleKind.Heart;
                p.Pos = new Vec2(at.X + (float)(rng.NextDouble() - 0.5) * 26f,
                                 at.Y + (float)(rng.NextDouble() - 0.5) * 16f);
                p.Vel = new Vec2((float)(rng.NextDouble() - 0.5) * 34f, -46f - (float)rng.NextDouble() * 42f);
                p.MaxLife = 1.1f + (float)rng.NextDouble() * 0.7f;
                p.Life = p.MaxLife;
                p.Size = 8f + (float)rng.NextDouble() * 6f;
                p.Color = color;
                p.Drag = 1.6f;
                p.Gravity = -6f;
                p.Rot = (float)(rng.NextDouble() - 0.5) * 0.5f;
                p.RotSpeed = (float)(rng.NextDouble() - 0.5) * 1.6f;
                p.Seed = (float)rng.NextDouble() * 10f;
                p.Dead = false;
                Spawn(p);
            }
        }

        public void Bubbles(Vec2 at, int count, float spread)
        {
            Random rng = Rng.Shared;
            for (int i = 0; i < count; i++)
            {
                Particle p = Take();
                p.Kind = ParticleKind.Bubble;
                p.Pos = new Vec2(at.X + (float)(rng.NextDouble() - 0.5) * spread,
                                 at.Y + (float)(rng.NextDouble() - 0.5) * spread * 0.5f);
                p.Vel = new Vec2((float)(rng.NextDouble() - 0.5) * 8f, -22f - (float)rng.NextDouble() * 26f);
                p.MaxLife = 1.5f + (float)rng.NextDouble() * 1.4f;
                p.Life = p.MaxLife;
                p.Size = 1.6f + (float)rng.NextDouble() * 2.6f;
                p.Color = Color.FromArgb(255, 190, 236, 255);
                p.Drag = 0.4f;
                p.Gravity = -4f;
                p.Seed = (float)rng.NextDouble() * 10f;
                p.Dead = false;
                Spawn(p);
            }
        }

        public void Sparks(Vec2 at, int count, Color color, float speed)
        {
            Random rng = Rng.Shared;
            for (int i = 0; i < count; i++)
            {
                Particle p = Take();
                p.Kind = ParticleKind.Spark;
                p.Pos = new Vec2(at.X, at.Y);
                double ang = rng.NextDouble() * Math.PI * 2.0;
                float sp = speed * (0.4f + (float)rng.NextDouble());
                p.Vel = new Vec2((float)Math.Cos(ang) * sp, (float)Math.Sin(ang) * sp);
                p.MaxLife = 0.42f + (float)rng.NextDouble() * 0.5f;
                p.Life = p.MaxLife;
                p.Size = 1.4f + (float)rng.NextDouble() * 2.2f;
                p.Color = color;
                p.Drag = 3.4f;
                p.Gravity = 40f;
                p.Dead = false;
                Spawn(p);
            }
        }

        public void Exclaim(Vec2 at)
        {
            Particle p = Take();
            p.Kind = ParticleKind.Exclaim;
            p.Pos = new Vec2(at.X, at.Y);
            p.Vel = new Vec2(0f, -18f);
            p.MaxLife = 0.95f;
            p.Life = p.MaxLife;
            p.Size = 13f;
            p.Color = Theme.Amber;
            p.Drag = 2.2f;
            p.Gravity = 0f;
            p.Dead = false;
            Spawn(p);
        }

        public void Ring(Vec2 at, Color color, float size)
        {
            Particle p = Take();
            p.Kind = ParticleKind.Ring;
            p.Pos = new Vec2(at.X, at.Y);
            p.Vel = Vec2.Zero;
            p.MaxLife = 0.55f;
            p.Life = p.MaxLife;
            p.Size = size;
            p.Color = color;
            p.Drag = 0f;
            p.Gravity = 0f;
            p.Dead = false;
            Spawn(p);
        }

        public void Crumbs(Vec2 at, int count, Color color)
        {
            Random rng = Rng.Shared;
            for (int i = 0; i < count; i++)
            {
                Particle p = Take();
                p.Kind = ParticleKind.Crumb;
                p.Pos = new Vec2(at.X, at.Y);
                p.Vel = new Vec2((float)(rng.NextDouble() - 0.5) * 70f, -30f - (float)rng.NextDouble() * 40f);
                p.MaxLife = 0.5f + (float)rng.NextDouble() * 0.4f;
                p.Life = p.MaxLife;
                p.Size = 1.5f + (float)rng.NextDouble() * 1.8f;
                p.Color = color;
                p.Drag = 2.0f;
                p.Gravity = 260f;
                p.Dead = false;
                Spawn(p);
            }
        }
    }

    internal static class Rng
    {
        private static readonly Random _shared = new Random();
        public static Random Shared
        {
            get { return _shared; }
        }

        public static float Range(float lo, float hi)
        {
            return lo + (float)_shared.NextDouble() * (hi - lo);
        }

        public static int Range(int lo, int hiExclusive)
        {
            if (hiExclusive <= lo) return lo;
            return _shared.Next(lo, hiExclusive);
        }
    }
}
