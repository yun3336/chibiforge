Shader "Chibi/Lit2DNormal"
{
    // ChibiForge 2D 動態打光著色器（支援自動生成之同步 UV 法線圖集 _NormalMap、點光與邊緣光）
    Properties
    {
        [PerRendererData] _MainTex ("Diffuse Atlas", 2D) = "white" {}
        _NormalMap ("Normal Map Atlas", 2D) = "bump" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _LightDir ("Light Direction (XY, Z)", Vector) = (0.4, 0.5, 0.75, 0)
        _LightColor ("Light Color", Color) = (1, 0.96, 0.88, 1)
        _AmbientColor ("Ambient Color", Color) = (0.28, 0.30, 0.36, 1)
        _NormalStrength ("Normal Strength", Range(0, 2.5)) = 1.0
        _RimStrength ("Rim Light Strength", Range(0, 2.0)) = 0.45
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos   : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv    : TEXCOORD0;
            };

            sampler2D _MainTex;
            sampler2D _NormalMap;
            fixed4 _Color;
            float4 _LightDir;
            fixed4 _LightColor;
            fixed4 _AmbientColor;
            float _NormalStrength;
            float _RimStrength;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 albedo = tex2D(_MainTex, i.uv) * i.color;
                if (albedo.a <= 0.004) discard;
                float3 n = UnpackNormal(tex2D(_NormalMap, i.uv));
                n.xy *= _NormalStrength;
                n = normalize(n);
                float3 l = normalize(_LightDir.xyz);
                float ndl = max(0.0, dot(n, l));
                float rim = pow(saturate(1.0 - max(0.0, n.z)), 2.0) * _RimStrength * (0.25 + 0.75 * ndl);
                fixed3 lit = albedo.rgb * (_AmbientColor.rgb + _LightColor.rgb * ndl) + _LightColor.rgb * rim;
                return fixed4(lit, albedo.a);
            }
            ENDCG
        }
    }
}
