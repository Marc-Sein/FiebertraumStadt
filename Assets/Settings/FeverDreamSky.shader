Shader "Custom/FeverDreamSky"
{
    SubShader
    {
        Tags
        {
            "RenderType" = "Background"
            "Queue" = "Background"
            "PreviewType" = "Skybox"
        }
        Cull Off
        ZWrite Off
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float h = dir.y * 0.5 + 0.5;

                // kranker Sonnenuntergang: Gift-Orange -> Magenta -> Tiefviolett
                fixed3 horizon = fixed3(0.78, 0.40, 0.28);
                fixed3 mid     = fixed3(0.52, 0.16, 0.42);
                fixed3 top     = fixed3(0.07, 0.02, 0.14);

                fixed3 col = lerp(horizon, mid, saturate(h * 2.0));
                col = lerp(col, top, saturate((h - 0.45) * 2.2));

                // fremde Sonne in Krankheitsfarben
                float3 sunDir = normalize(float3(0.45, 0.12, 1.0));
                float sun = pow(saturate(dot(dir, sunDir)), 80.0);
                col += fixed3(1.0, 0.65, 0.85) * sun * 1.6;
                float halo = pow(saturate(dot(dir, sunDir)), 8.0);
                col += fixed3(0.9, 0.3, 0.6) * halo * 0.22;

                // leichtes Korn gegen Banding
                float n = frac(sin(dot(dir.xz, float2(12.9898, 78.233))) * 43758.5453);
                col += (n - 0.5) * 0.02;

                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
}