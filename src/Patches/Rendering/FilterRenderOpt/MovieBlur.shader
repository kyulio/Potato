// Portable counterpart of MovieBlur.glsl. The first pass samples the diagonal;
// the second combines whole and half-pixel offsets along the other diagonal.
Shader "Hidden/Potato/MovieBlur" {
    Properties { _MainTex ("", 2D) = "white" {} }
    SubShader {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass {
            HLSLPROGRAM
#pragma vertex vert_img
#pragma fragment frag
#pragma target 4.0
#include "UnityCG.cginc"
#define PASS 0
Texture2D _MainTex;
float4 _Shift;
#if PASS == 0
SamplerState sampler_MainTex;
float4 _Texel;
float4 frag(v2f_img input) : SV_Target {
    float4 sum = 0;
    [unroll] for (int i = -5; i < 5; i++)
        sum += _MainTex.SampleLevel(sampler_MainTex, (input.pos.xy + _Shift.xy + i * _Shift.z) * _Texel.xy, 0);
    return sum * 0.1;
}
#else
Texture2D _PotatoHalf;
float4 _Steps[24];
float4 frag(v2f_img input) : SV_Target {
    int2 at = int2(input.pos.xy) + int(_Shift.z);
    float4 sum = 0;
    [loop] for (int i = 0; i < int(_Shift.x); i++) {
        int d = int(_Steps[i].x);
        sum += _MainTex.Load(int3(at + int2(d, -d), 0)) * _Steps[i].y;
    }
    [loop] for (int j = int(_Shift.x); j < int(_Shift.y); j++) {
        int d = int(_Steps[j].x);
        sum += _PotatoHalf.Load(int3(at + int2(d, -d), 0)) * _Steps[j].y;
    }
    return sum;
}
#endif
            ENDHLSL
        }
    }
}
