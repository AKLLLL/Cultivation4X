Shader "Cultivation4X/Map/Sect Territory Art"
{
    Properties
    {
        _MainTex ("Artwork", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test", Float) = 8
        _SeedlingTex ("Seedling rows", 2D) = "white" {}
        _CropMaturity ("Harvest cycle (-1 disables)", Float) = -1
        _Ground ("Project on terrain", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Cull Off
        ZWrite Off
        ZTest [_ZTest]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex, _SeedlingTex;
            float _CropMaturity;
            float _Ground, _WorldMapCurveStrength;
            float3 _WorldMapCurveOrigin;
            struct Input { float4 pos : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Output { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            Output vert(Input v)
            {
                Output o;
                float3 world = mul(unity_ObjectToWorld, v.pos).xyz;
                float2 delta = world.xz - _WorldMapCurveOrigin.xz;
                world.y -= _Ground * _WorldMapCurveStrength * dot(delta, delta);
                o.pos = UnityWorldToClipPos(world);
                o.uv = _Ground > 0.5 ? world.xz : v.uv;
                o.color = v.color;
                return o;
            }
            fixed4 frag(Output i) : SV_Target
            {
                float2 uv = i.uv;
                // Mirror the plain central meadow; the painted horizon props must not repeat per cell.
                if (_Ground > 0.5) uv = float2(0.31, 0.27) + abs(frac(uv * 0.075) * 2 - 1) * float2(0.38, 0.42);
                fixed4 art = tex2D(_MainTex, uv);
                if (_CropMaturity >= 0)
                {
                    // Beds run diagonally. Keep the first strip planted after harvest;
                    // the remaining rows fill as the next crop is tended.
                    float acrossBeds = saturate(uv.x - 0.42 * (uv.y - 0.5));
                    float edge = lerp(0.27, 1.04, saturate(_CropMaturity));
                    float grown = 1 - smoothstep(edge - 0.035, edge, acrossBeds);
                    fixed4 young = tex2D(_SeedlingTex, uv);
                    art = lerp(young, art, grown);
                }
                return art * i.color;
            }
            ENDCG
        }
    }
}
