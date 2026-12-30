Shader "Lantern/Illustrated" {
Properties {_MainTex("Paper",2D)="white"{} }
SubShader {
Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
Pass {
Cull Off ZTest Always ZWrite Off
Blend SrcAlpha OneMinusSrcAlpha
CGPROGRAM
#pragma vertex artwork
#pragma fragment paint
#include "UnityCG.cginc"
sampler2D _MainTex;
struct at {float4 vertex:POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
struct screenPoint {float4 p:SV_POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
screenPoint artwork(at x){
    screenPoint r;
    r.p=UnityObjectToClipPos(x.vertex);
    r.color=x.color;r.uv=x.uv;
    return r;
}
half4 paint(screenPoint f):SV_Target{return tex2D(_MainTex,f.uv)*f.color;}
ENDCG
}
}
}
