Shader "Lantern/Halo" {
Properties { _Color ("Tint", Color)=(1,1,1,1) _Curve ("Curve", Float)=1 }
SubShader {
Tags{"Queue"="Transparent-1" "RenderType"="Transparent" "IgnoreProjector"="True"}
Blend SrcAlpha OneMinusSrcAlpha
ZWrite Off
Cull Off
Pass {
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "UnityCG.cginc"
float4 _Color;
float _Curve;
struct v2f { float4 pos:SV_POSITION; float2 v:TEXCOORD0; };
v2f vert(appdata_base v) {
 v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.v=v.texcoord.xy*2-1; return o;
}
float4 frag(v2f i):SV_Target {
 return float4(_Color.rgb,_Color.a*pow(saturate(1-dot(i.v,i.v)),_Curve));
}
ENDCG
}
}
}
