// Procedural instancing: per-instance matrix + colour from structured buffers (Graphics.RenderMeshPrimitives).
Shader "War/Instanced"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            StructuredBuffer<float4x4> _M;
            StructuredBuffer<float4> _C;
            struct A { float3 p : POSITION; float3 n : NORMAL; uint id : SV_InstanceID; };
            struct V { float4 p : SV_POSITION; float3 n : TEXCOORD0; float3 c : TEXCOORD1; float3 w : TEXCOORD2; };
            V vert(A a)
            {
                V o; float4x4 m = _M[a.id];
                float3 w = mul(m, float4(a.p, 1)).xyz;
                o.p = TransformWorldToHClip(w); o.n = mul((float3x3)m, a.n); o.c = _C[a.id].rgb; o.w = w;
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.n + 1e-5);
                float l = saturate(dot(n, normalize(float3(.35, .85, .25)))) * .7 + .36 + .1 * n.y;
                float3 c = i.c * l;
                float f = saturate((distance(i.w, _WorldSpaceCameraPos) - 180) / 520);
                return half4(lerp(c, float3(.62, .7, .78), f * .85), 1);
            }
            ENDHLSL
        }
    }
}
