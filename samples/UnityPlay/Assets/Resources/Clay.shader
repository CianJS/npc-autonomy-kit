Shader "Lantern/Clay" {
Properties { _Color("Tint",Color)=(1,1,1,1) _Flat("Emissive",Float)=0 _Portrait("Portrait",Float)=0 }
SubShader {
Tags { "RenderType"="Opaque" "Queue"="Geometry" }
Pass {
Tags { "LightMode"="ForwardBase" }
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
#include "UnityCG.cginc"
#include "AutoLight.cginc"
struct v2f { float4 pos:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; SHADOW_COORDS(2) };
float4 _Color, _Moon, _Sky, _Warm, _Haze;
float4 _Bulbs[6],_Glows[6];
float _Flat, _Portrait;
float4 _FogParams;
v2f vert(appdata_base v) {
    v2f o;
    o.pos=UnityObjectToClipPos(v.vertex);
    o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
    o.normal=UnityObjectToWorldNormal(v.normal);
    TRANSFER_SHADOW(o)
    return o;
}
float4 frag(v2f i):SV_Target {
    if (_Flat > 0.5) return _Color;
    float3 N=normalize(i.normal), V=normalize(_WorldSpaceCameraPos-i.world);
    if (_Portrait > .5) {
        float3 eyeN = mul((float3x3)UNITY_MATRIX_V,N);
        float diffuse = saturate(dot(eyeN,normalize(float3(-.45,.79,.77)))*.83+.17);
        float rim = pow(1-saturate(eyeN.z),3.0);
        return float4(saturate(_Color.rgb*(float3(.64,.6,.68)+diffuse*float3(.55,.53,.43))+rim*float3(.22,.145,.105)),1);
    }
    float3 L=normalize(_WorldSpaceLightPos0.xyz);
    float nl=dot(N,L);
    float shade=SHADOW_ATTENUATION(i);
    float key=saturate(nl*.85+.24)*shade;
    float3 c=_Color.rgb*(_Moon.rgb+_Sky.rgb*(N.y*.5+.5)+_Warm.rgb*key);
    c += (.016+pow(saturate(dot(N,normalize(L+V))),18)*.10)*_Warm.rgb*key;
    float edge=pow(saturate(1-dot(N,V)),3);
    c+=edge*saturate(N.y+.35)*(.22*_Warm.rgb+_Sky.rgb*.24);
    [unroll] for(int n=0;n<6;n++) {
        float3 diff=_Bulbs[n].xyz-i.world;
        float fade=saturate(1-dot(diff,diff)*_Bulbs[n].w);
        float light=saturate(dot(N,normalize(diff))*.68+.48);
        c+=(_Color.rgb+.22)*_Glows[n].rgb*light*(fade*fade);
    }
    float d=dot(i.world,_FogParams.xyz)+_FogParams.w;
    c=lerp(c,_Haze.rgb,saturate(d)*_Haze.w);
    return float4(saturate(c),1);
}
ENDCG
}
UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
}
}
