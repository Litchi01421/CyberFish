using System;

namespace CyberFish.Sim
{
    internal struct Vec2
    {
        public float X;
        public float Y;

        public Vec2(float x, float y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0f, 0f);

        public float Length { get { return (float)Math.Sqrt(X * X + Y * Y); } }
        public float LengthSq { get { return X * X + Y * Y; } }

        public Vec2 Normalized
        {
            get
            {
                float len = Length;
                if (len < 0.0001f) return new Vec2(1f, 0f);
                return new Vec2(X / len, Y / len);
            }
        }

        public static Vec2 FromAngle(float radians)
        {
            return new Vec2((float)Math.Cos(radians), (float)Math.Sin(radians));
        }

        public static Vec2 operator +(Vec2 a, Vec2 b) { return new Vec2(a.X + b.X, a.Y + b.Y); }
        public static Vec2 operator -(Vec2 a, Vec2 b) { return new Vec2(a.X - b.X, a.Y - b.Y); }
        public static Vec2 operator -(Vec2 a) { return new Vec2(-a.X, -a.Y); }
        public static Vec2 operator *(Vec2 a, float k) { return new Vec2(a.X * k, a.Y * k); }
        public static Vec2 operator /(Vec2 a, float k) { return new Vec2(a.X / k, a.Y / k); }

        public static Vec2 Lerp(Vec2 a, Vec2 b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        public float DistanceTo(Vec2 other)
        {
            float dx = X - other.X;
            float dy = Y - other.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public float DistanceSqTo(Vec2 other)
        {
            float dx = X - other.X;
            float dy = Y - other.Y;
            return dx * dx + dy * dy;
        }
    }

    internal static class Mathf
    {
        public const float PI = (float)Math.PI;
        public const float TWO_PI = (float)(Math.PI * 2.0);
        public const float HALF_PI = (float)(Math.PI * 0.5);

        public static float Clamp(float v, float lo, float hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        public static float Clamp01(float v) { return Clamp(v, 0f, 1f); }

        public static float WrapAngle(float a)
        {
            while (a > PI) a -= TWO_PI;
            while (a < -PI) a += TWO_PI;
            return a;
        }

        public static float Lerp(float a, float b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return a + (b - a) * t;
        }

        /// <summary>与帧率无关的指数逼近系数。</summary>
        public static float Damp(float rate, float dt)
        {
            return 1f - (float)Math.Exp(-rate * dt);
        }

        public static float SmoothStep(float t)
        {
            t = Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        public static float EaseOutCubic(float t)
        {
            t = Clamp01(t);
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        public static float EaseInOutQuad(float t)
        {
            t = Clamp01(t);
            if (t < 0.5f) return 2f * t * t;
            return 1f - (float)Math.Pow(-2f * t + 2f, 2f) / 2f;
        }

        public static float Sin01(float phase01)
        {
            return (float)Math.Sin(phase01 * TWO_PI);
        }

        public static float Sin(float a) { return (float)Math.Sin(a); }
        public static float Cos(float a) { return (float)Math.Cos(a); }
        public static float Abs(float a) { return a < 0f ? -a : a; }
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static int Max(int a, int b) { return a > b ? a : b; }
        public static int Min(int a, int b) { return a < b ? a : b; }
    }
}
