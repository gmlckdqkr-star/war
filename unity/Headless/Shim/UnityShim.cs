// Minimal stand-ins for Unity.Mathematics / Unity.Collections / Unity.Jobs / Unity.Burst so the pure battle
// simulation (Assets/Scripts/BattleSim*.cs, WarDefs.cs, Chapters/) builds and runs headless under plain .NET.
// Jobs run synchronously in schedule order. Math follows Unity's definitions; Random is Unity's xorshift32.
// Results are close to, not bit-identical with, Burst-compiled play (float rounding differs).
using System;
namespace Unity.Burst { public class BurstCompileAttribute : Attribute { public bool CompileSynchronously { get; set; } } }
namespace Unity.Collections
{
    public enum Allocator { Invalid, None, Temp, TempJob, Persistent }
    public class ReadOnlyAttribute : Attribute { }
    public class WriteOnlyAttribute : Attribute { }
    public class NativeDisableParallelForRestrictionAttribute : Attribute { }
    public struct NativeArray<T> : IDisposable where T : struct
    {
        T[] a;
        public NativeArray(int n, Allocator al) { a = new T[n]; }
        public NativeArray(T[] src, Allocator al) { a = (T[])src.Clone(); }
        public T this[int i] { get => a[i]; set => a[i] = value; }
        public int Length => a.Length;
        public bool IsCreated => a != null;
        public void Dispose() { a = null; }
        public void CopyFrom(NativeArray<T> o) => Array.Copy(o.a, a, a.Length);
        public T[] ToArray() => (T[])a.Clone();
    }
}
namespace Unity.Jobs
{
    public interface IJob { void Execute(); }
    public interface IJobParallelFor { void Execute(int i); }
    public struct JobHandle { public void Complete() { } public static JobHandle CombineDependencies(JobHandle a, JobHandle b) => default; }
    public static class JobExt
    {
        public static JobHandle Schedule<T>(this T j, JobHandle dep = default) where T : struct, IJob { j.Execute(); return default; }
        public static JobHandle Schedule<T>(this T j, int n, int batch, JobHandle dep = default) where T : struct, IJobParallelFor { for (int i = 0; i < n; i++) j.Execute(i); return default; }
        public static void Run<T>(this T j) where T : struct, IJob => j.Execute();
    }
}
namespace Unity.Mathematics
{
    public struct float2
    {
        public float x, y;
        public float2(float x, float y) { this.x = x; this.y = y; }
        public static implicit operator float2(float v) => new float2(v, v);
        public static float2 operator +(float2 a, float2 b) => new float2(a.x + b.x, a.y + b.y);
        public static float2 operator -(float2 a, float2 b) => new float2(a.x - b.x, a.y - b.y);
        public static float2 operator *(float2 a, float2 b) => new float2(a.x * b.x, a.y * b.y);
        public static float2 operator /(float2 a, float2 b) => new float2(a.x / b.x, a.y / b.y);
        public static float2 operator *(float2 a, float b) => new float2(a.x * b, a.y * b);
        public static float2 operator *(float b, float2 a) => new float2(a.x * b, a.y * b);
        public static float2 operator /(float2 a, float b) => new float2(a.x / b, a.y / b);
        public static float2 operator +(float2 a, float b) => new float2(a.x + b, a.y + b);
        public static float2 operator -(float2 a, float b) => new float2(a.x - b, a.y - b);
        public static float2 operator -(float2 a) => new float2(-a.x, -a.y);
        public float2 yx => new float2(y, x);
        public override string ToString() => $"({x:0.##}, {y:0.##})";
    }
    public struct float3
    {
        public float x, y, z;
        public float3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static implicit operator float3(float v) => new float3(v, v, v);
        public float2 xz { get => new float2(x, z); set { x = value.x; z = value.y; } }
        public float2 xy => new float2(x, y);
        public static float3 operator +(float3 a, float3 b) => new float3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static float3 operator -(float3 a, float3 b) => new float3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static float3 operator *(float3 a, float b) => new float3(a.x * b, a.y * b, a.z * b);
        public static float3 operator *(float b, float3 a) => new float3(a.x * b, a.y * b, a.z * b);
        public static float3 operator /(float3 a, float b) => new float3(a.x / b, a.y / b, a.z / b);
        public static float3 operator -(float3 a) => new float3(-a.x, -a.y, -a.z);
    }
    public struct float4
    {
        public float x, y, z, w;
        public float4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static implicit operator float4(float v) => new float4(v, v, v, v);
        public float2 xz => new float2(x, z);
        public float3 xyz => new float3(x, y, z);
    }
    public struct int2 { public int x, y; public int2(int x, int y) { this.x = x; this.y = y; } }
    public struct uint2 { public uint x, y; public uint2(uint x, uint y) { this.x = x; this.y = y; } }

    public static class math
    {
        public const float PI = 3.14159265358979323846f;
        public static float2 float2(float x, float y) => new float2(x, y);
        public static float2 float2(float v) => new float2(v, v);
        public static float3 float3(float x, float y, float z) => new float3(x, y, z);
        public static float3 float3(float2 xy, float z) => new float3(xy.x, xy.y, z);
        public static float3 float3(float v) => new float3(v, v, v);
        public static float4 float4(float x, float y, float z, float w) => new float4(x, y, z, w);
        public static float4 float4(float v) => new float4(v, v, v, v);
        public static int2 int2(int x, int y) => new int2(x, y);
        public static float abs(float v) => Math.Abs(v);
        public static int abs(int v) => Math.Abs(v);
        public static float2 abs(float2 v) => new float2(Math.Abs(v.x), Math.Abs(v.y));
        public static float min(float a, float b) => a < b ? a : b;
        public static float max(float a, float b) => a > b ? a : b;
        public static int min(int a, int b) => a < b ? a : b;
        public static int max(int a, int b) => a > b ? a : b;
        public static uint min(uint a, uint b) => a < b ? a : b;
        public static uint max(uint a, uint b) => a > b ? a : b;
        public static float2 min(float2 a, float2 b) => new float2(min(a.x, b.x), min(a.y, b.y));
        public static float2 max(float2 a, float2 b) => new float2(max(a.x, b.x), max(a.y, b.y));
        public static float clamp(float v, float a, float b) => max(a, min(b, v));
        public static float2 clamp(float2 v, float2 a, float2 b) => max(a, min(b, v));
        public static int clamp(int v, int a, int b) => max(a, min(b, v));
        public static float saturate(float v) => clamp(v, 0f, 1f);
        public static float lerp(float a, float b, float t) => a + (b - a) * t;
        public static float2 lerp(float2 a, float2 b, float t) => a + (b - a) * t;
        public static float3 lerp(float3 a, float3 b, float t) => a + (b - a) * t;
        public static float smoothstep(float a, float b, float x) { var t = saturate((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        public static float sin(float v) => MathF.Sin(v);
        public static float cos(float v) => MathF.Cos(v);
        public static float atan2(float y, float x) => MathF.Atan2(y, x);
        public static float sqrt(float v) => MathF.Sqrt(v);
        public static float round(float v) => MathF.Round(v, MidpointRounding.ToEven);
        public static float floor(float v) => MathF.Floor(v);
        public static float ceil(float v) => MathF.Ceiling(v);
        public static float sign(float v) => v > 0 ? 1f : v < 0 ? -1f : 0f;
        public static float dot(float2 a, float2 b) => a.x * b.x + a.y * b.y;
        public static float dot(float3 a, float3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static float lengthsq(float2 v) => dot(v, v);
        public static float lengthsq(float3 v) => dot(v, v);
        public static float length(float2 v) => MathF.Sqrt(dot(v, v));
        public static float length(float3 v) => MathF.Sqrt(dot(v, v));
        public static float distance(float2 a, float2 b) => length(a - b);
        public static float distance(float3 a, float3 b) => length(a - b);
        public static float distancesq(float2 a, float2 b) => lengthsq(a - b);
        public static float distancesq(float3 a, float3 b) => lengthsq(a - b);
        public static float2 normalize(float2 v) => v / length(v);
        public static float2 normalizesafe(float2 v, float2 def = default) { float l = lengthsq(v); return l > 1.175494351e-38f ? v / MathF.Sqrt(l) : def; }
        public static float asfloat(uint v) => BitConverter.Int32BitsToSingle((int)v);
    }

    public struct Random
    {
        public uint state;
        public Random(uint seed) { state = seed; if (state == 0) throw new ArgumentException("seed must be non-zero"); NextState(); }
        public static Random CreateFromIndex(uint index) => new Random(WangHash(index + 62u));
        static uint WangHash(uint n) { n = (n ^ 61u) ^ (n >> 16); n *= 9u; n = n ^ (n >> 4); n *= 0x27d4eb2du; n = n ^ (n >> 15); return n; }
        uint NextState() { uint t = state; state ^= state << 13; state ^= state >> 17; state ^= state << 5; return t; }
        public float NextFloat() => math.asfloat(0x3f800000u | (NextState() >> 9)) - 1f;
        public float NextFloat(float min, float max) => NextFloat() * (max - min) + min;
        public float2 NextFloat2() { float a = NextFloat(); float b = NextFloat(); return new float2(a, b); }
        public float2 NextFloat2(float2 min, float2 max) => NextFloat2() * (max - min) + min;
        public int NextInt(int max) => (int)((NextState() * (ulong)max) >> 32);
        public int NextInt(int min, int max) => NextInt(max - min) + min;
        public uint NextUInt() => NextState() - 1u;
    }
}
