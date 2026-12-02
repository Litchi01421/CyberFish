using System;
using System.Drawing;
using CyberFish.Core;

namespace CyberFish.Sim
{
    /// <summary>鱼食：落下、摇摆、沉底、慢慢消散。</summary>
    internal class Food
    {
        public const float DefaultLifetime = 30f;

        public Vec2 Pos;
        public float Radius = 5.5f;
        public float Life = DefaultLifetime;
        public float MaxLife = DefaultLifetime;
        public float SwayPhase;
        public float SwayAmp;
        public float SpawnT;
        public float FloorY;
        public bool Resting;
        public bool Dead;
        public RectangleF LastBounds;

        public float Alpha
        {
            get
            {
                float fadeIn = Mathf.Clamp01(SpawnT * 1.6f);
                float fadeOut = Mathf.Clamp01(Life / 5f);
                return fadeIn * fadeOut;
            }
        }

        public static Food Create(Vec2 at, World world)
        {
            Food f = new Food();
            f.Pos = at;
            f.SwayPhase = Rng.Range(0f, Mathf.TWO_PI);
            f.SwayAmp = Rng.Range(0.6f, 1.8f);
            f.FloorY = world.FloorAt(at, 10f);
            f.MaxLife = DefaultLifetime;
            f.Life = DefaultLifetime;
            return f;
        }

        public void Update(float dt)
        {
            SpawnT = Mathf.Clamp01(SpawnT + dt / 0.18f);
            Life -= dt;
            if (Life <= 0f)
            {
                Dead = true;
                return;
            }

            SwayPhase += dt * 2.1f;

            if (!Resting)
            {
                float fall = 52f * dt;
                Pos = new Vec2(Pos.X + (float)Math.Sin(SwayPhase) * SwayAmp * 14f * dt, Pos.Y + fall);
                if (Pos.Y >= FloorY)
                {
                    Pos = new Vec2(Pos.X, FloorY);
                    Resting = true;
                }
            }
            else
            {
                Pos = new Vec2(Pos.X + (float)Math.Sin(SwayPhase) * SwayAmp * 4f * dt, Pos.Y);
            }
        }

        public bool HitTest(Vec2 p)
        {
            return p.DistanceSqTo(Pos) <= (Radius + 9f) * (Radius + 9f);
        }

        public RectangleF BoundsF()
        {
            float r = Radius + 16f;
            return new RectangleF(Pos.X - r, Pos.Y - r, r * 2f, r * 2f);
        }
    }
}
