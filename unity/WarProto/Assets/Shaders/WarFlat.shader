// Flat-colour lit shader for static grey-box geometry (terrain, castle). SRP-batcher compatible.
Shader "War/Flat"
{
    Properties { _BaseColor("Color", Color) = (1,1,1,1) _Ground("Ground grid", Float) = 0 _VC("Vertex colour", Float) = 0 }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor; float _Ground; float _VC;
            CBUFFER_END
            struct A { float3 p : POSITION; float3 n : NORMAL; float4 c : COLOR; };
            struct V { float4 p : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; float3 c : TEXCOORD2; };
            V vert(A a) { V o; o.w = TransformObjectToWorld(a.p); o.p = TransformWorldToHClip(o.w); o.n = TransformObjectToWorldNormal(a.n); o.c = _VC > 0 ? a.c.rgb : 1; return o; }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.n);
                float3 c = _BaseColor.rgb * i.c;
                if (_Ground > 1.5) { float2 g = abs(frac(i.w.xz / 10) - .5); c *= 1 - .03 * step(.48, max(g.x, g.y)); }   // painted terrain: faint grid only
                else if (_Ground > 0)
                {
                    c = lerp(c, float3(.47, .47, .45), saturate((i.w.y - 5) / 9) + saturate((.8 - n.y) * 3));
                    float2 g = abs(frac(i.w.xz / 10) - .5);
                    c *= 1 - .06 * step(.47, max(g.x, g.y));
                }
                float l = saturate(dot(n, normalize(float3(.35, .85, .25)))) * .7 + .36 + .1 * n.y;
                float f = saturate((distance(i.w, _WorldSpaceCameraPos) - 180) / 520);
                return half4(lerp(c * l, float3(.62, .7, .78), f * .85), 1);
            }
            ENDHLSL
        }
    }
}
