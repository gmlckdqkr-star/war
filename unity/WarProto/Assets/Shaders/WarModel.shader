// Gate 1c: instanced low-poly models (soldiers, the lord, siege engines) from the Blender FBX.
// Per instance: _M matrix, _C (team rgb, hit flash), _D (gait phase, moving 0..1, attack 0..1, team 0/1).
// Per vertex: colour rgb (+ a = cloth wave weight), uv.x part id, uv.y team tint. Parts are swung about pivots in the
// vertex shader, so a whole army walks, strikes and flutters without bones.
Shader "War/Model"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            StructuredBuffer<float4x4> _M;
            StructuredBuffer<float4> _C;
            StructuredBuffer<float4> _D;
            int _Base;
            float4 _ArmPivot;   // xyz shoulder of the weapon arm
            float4 _Arm;        // x idle angle, y strike angle, z thrust (m), w walk sway
            struct A { float3 p : POSITION; float3 n : NORMAL; float4 c : COLOR; float2 uv : TEXCOORD0; uint id : SV_InstanceID; };
            struct V { float4 p : SV_POSITION; float3 n : TEXCOORD0; float3 c : TEXCOORD1; float3 w : TEXCOORD2; };

            float3 RotX(float3 v, float a) { float s = sin(a), c = cos(a); return float3(v.x, v.y * c - v.z * s, v.y * s + v.z * c); }
            void Swing(inout float3 p, inout float3 n, float3 piv, float a) { p = RotX(p - piv, a) + piv; n = RotX(n, a); }

            V vert(A a)
            {
                uint k = (uint)_Base + a.id;
                float4x4 m = _M[k]; float4 c = _C[k]; float4 d = _D[k];
                int part = (int)(a.uv.x + .5);
                float3 p = a.p, n = a.n;
                float sw = sin(d.x), mv = d.y, atk = d.z;
                float t = _Time.y + k * .37;
                if (part == 1) Swing(p, n, float3(0, .85, 0), sw * .6 * mv);
                else if (part == 2) Swing(p, n, float3(0, .85, 0), -sw * .6 * mv);
                else if (part == 3) { Swing(p, n, _ArmPivot.xyz, lerp(_Arm.x, _Arm.y, atk) + sw * _Arm.w * mv); p.z += atk * _Arm.z; }
                else if (part == 4) Swing(p, n, float3(0, _ArmPivot.y, 0), -sw * .18 * mv);
                else if (part == 5) Swing(p, n, float3(0, 1.0, .68), sw * .75 * mv);
                else if (part == 6) Swing(p, n, float3(0, 1.0, -.68), -sw * .75 * mv);
                else if (part == 7 && d.w < .5) p = float3(0, 1.7, 0);     // ally-only piece on an enemy: collapsed away
                else if (part == 8 && d.w > .5) p = float3(0, 1.7, 0);     // enemy-only piece on an ally
                else if (part == 9) p.x += sin(t * 6 - p.z * 2.2) * .22 * a.c.a;                       // banner cloth
                else if (part == 10) { p.x += sin(t * 4 - p.y * 3) * .06 * a.c.a; p.z -= (.1 + .35 * mv) * a.c.a; }   // cape streams back
                float3 w = mul(m, float4(p, 1)).xyz;
                V o; o.p = TransformWorldToHClip(w); o.n = mul((float3x3)m, n); o.w = w;
                float3 col = a.c.rgb * (a.uv.y > .5 ? c.rgb : 1);
                o.c = c.a >= 0 ? lerp(col, float3(1, 1, 1), saturate(c.a) * .85) : col * (1 + c.a);   // hit flash / burnt, dead
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.n + 1e-5);
                float l = saturate(dot(n, normalize(float3(.35, .85, .25)))) * .72 + .34 + .1 * n.y;
                float f = saturate((distance(i.w, _WorldSpaceCameraPos) - 180) / 520);
                return half4(lerp(i.c * l, float3(.62, .7, .78), f * .85), 1);
            }
            ENDHLSL
        }
    }
}
