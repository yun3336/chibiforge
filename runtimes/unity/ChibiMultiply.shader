Shader "Chibi/Multiply" {
  Properties { _MainTex ("Tex", 2D) = "white" {} _Color ("Color", Color) = (1,1,1,1) _Dark ("Dark", Color) = (0,0,0,1) }
  SubShader {
    Tags { "Queue"="Transparent" "RenderType"="Transparent" }
    GrabPass { }
    ZWrite Off Cull Off
    Blend One Zero
    Pass {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"
      sampler2D _MainTex; float4 _MainTex_ST; sampler2D _GrabTexture; fixed4 _Color; fixed4 _Dark;
      struct app { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
      struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float4 grab:TEXCOORD1; };
      v2f vert(app i) { v2f o; o.pos = UnityObjectToClipPos(i.vertex); o.uv = TRANSFORM_TEX(i.uv, _MainTex); o.grab = ComputeGrabScreenPos(o.pos); return o; }
      fixed4 frag(v2f i) : SV_Target {
        fixed4 tex = tex2D(_MainTex, i.uv);
        float3 Cs = tex.rgb * _Color.rgb + (1.0 - tex.rgb) * _Dark.rgb;
        float as = tex.a * _Color.a;
        fixed4 bg = tex2Dproj(_GrabTexture, UNITY_PROJ_COORD(i.grab));
        float ab = bg.a;
        float3 mixed = (1.0 - ab) * Cs + ab * (bg.rgb * Cs);
        float ao = as + ab * (1.0 - as);
        float3 premul = as * mixed + (1.0 - as) * (ab * bg.rgb);
        float3 straight = ao > 1e-4 ? premul / ao : bg.rgb;
        return fixed4(straight, ao);
      }
      ENDCG
    }
  }
}
