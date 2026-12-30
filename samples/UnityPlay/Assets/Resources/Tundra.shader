Shader "Lantern/Ridge" {
SubShader {
Tags { "RenderType"="Opaque" "Queue"="Geometry" }
Pass {
Tags { "LightMode"="ForwardBase" }
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#pragma multi_compile_fwdbase nolightmap nodynlightmap novertexlight
#include "UnityCG.cginc"
#include "AutoLight.cginc"
struct v2f {
 float4 pos:SV_POSITION;
 float3 world:TEXCOORD0;
 SHADOW_COORDS(1)
};
v2f vert(appdata_base v) {
 v2f o;
 o.pos=UnityObjectToClipPos(v.vertex);
 o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
 TRANSFER_SHADOW(o)
 return o;
}
float hash2(float2 p) {
 float3 h=frac(p.xyx * float3(.1271,.11369,.1431));
 h+=dot(h,h.yzx+31.62);
 return frac((h.x+h.y)*h.z);
}
float stone(float2 p) {
 float2 i=floor(p), f=frac(p);
 f=f*f*(3-2*f);
 float a=lerp(hash2(i),hash2(i+float2(1,0)),f.x);
 float b=lerp(hash2(i+float2(0,1)),hash2(i+1),f.x);
 return lerp(a,b,f.y);
}
float tread(float2 p) {
 float belt=abs(abs(p.y)-.37);
 return (1-smoothstep(.064,.129,belt))*(.4+.6*step(.33,frac(p.x*5.8+abs(p.y)*1.4)));
}
float4 frag(v2f i):SV_Target {
 float2 p=i.world.xz;
 float sand=stone(p*.88)*.57+stone(p*3.7)*.28+stone(p*12)*.15;
 float rough=hash2(floor(p*31));
 float halfRoad=.64+2.22*smoothstep(-9,-3,p.x);
 float side=p.y<0?-1:1;
 float d=abs(p.y)-halfRoad+.32*sin(p.x*.78+side*2)+.13*sin(p.x*1.7);
 float t=abs(d) + (sand-.5)*1.4;
 float3 rock=lerp(float3(.20,.27,.30),float3(.52,.53,.53),sand);
 float3 snow=lerp(float3(.49,.64,.73),float3(.95,.98,.98),saturate(.17+stone(p*.6)*.72+sand*.25));
 float3 soil=lerp(float3(.245,.238,.25),float3(.60,.555,.50),sand);
 float edge=smoothstep(1.2,1.74,t);
 float slush=smoothstep(.4,.66,sand+.17*edge+.16*smoothstep(3.9,5.3,abs(p.y)));
 float3 c=lerp(soil,rock,edge);
 c=lerp(c,snow,slush*lerp(.27,1,edge));
 float tire=tread(float2(p.x,d-.61)) + .88*tread(float2(p.x,d+.66));
 c*=1-.245*tire*smoothstep(.04,.45,sand);
 c+=.045*step(.59,frac(p.x*.87))*step(abs(d),.043);
 c+=.06*(rough-.5);
 // Weathered landing pad at the blue command post.
 float2 apron=p-float2(-9.35,0);
 float gutter=min(abs(frac(p.x/1.2)-.5),abs(frac(p.y/1.2)-.5));
 float concrete=1-smoothstep(1.88,2.07,max(abs(apron.x),abs(apron.y))-.23*sand);
 c=lerp(c,float3(.32,.382,.419)+.14*(sand-.5)-.076*(1-smoothstep(0,.023,gutter)),concrete);
 float paint=step(abs(apron.y),1.93)*step(abs(apron.x-1.87),.094);
 c=lerp(c,lerp(float3(.14,.17,.19),float3(1,.71,.23),step(.5,frac((p.x+p.y)*2.7))),paint);
 float2 pit=p-float2(1.15,.03);
 float crater=length(pit*float2(.72,1.4))+sand*.43;
 c*=1-.56*(1-smoothstep(.47,1.24,crater));
 float shade=SHADOW_ATTENUATION(i);
 c*=lerp(float3(.55,.67,.77),float3(1.08,1.04,.99),shade);
 c*=1-.31*smoothstep(5,8,abs(p.y));
 return float4(saturate(c),1);
}
ENDCG
}
}
}
