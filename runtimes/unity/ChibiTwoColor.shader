Shader "Chibi/TwoColor" {
  Properties { _MainTex ("Tex", 2D) = "white" {} _Color ("Color", Color) = (1,1,1,1) _Dark ("Dark", Color) = (0,0,0,1) }
  SubShader {
    Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
    ZWrite Off Cull Off
    Blend One OneMinusSrcAlpha
    Pass {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      sampler2D _MainTex; float4 _MainTex_ST; fixed4 _Color; fixed4 _Dark;
      struct app { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
      struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
      v2f vert(app i) { v2f o; o.pos = UnityObjectToClipPos(i.vertex); o.uv = TRANSFORM_TEX(i.uv, _MainTex); o.color = i.color * _Color; return o; }
      fixed4 frag(v2f i) : SV_Target {
        fixed4 tex = tex2D(_MainTex, i.uv);
        float3 rgb = tex.rgb * i.color.rgb + (1.0 - tex.rgb) * _Dark.rgb;
        float a = tex.a * i.color.a;
        return fixed4(rgb * a, a);
      }
      ENDCG
    }
  }
}
