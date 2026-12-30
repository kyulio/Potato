// The camera pack's Movie blur with a factor of 0: the mean of 10 x 10 samples on a diagonal grid, split into its two directions.
// PASS 0 takes the mean along (1, 1). It runs twice, the second time half a pixel further along (1, -1).
// PASS 1 joins both images along (1, -1). A sample between two of their positions is a mix of both, never a blurred one.
#ifdef VERTEX
#version 150
#extension GL_ARB_explicit_attrib_location : require
uniform vec4 hlslcc_mtx4x4unity_ObjectToWorld[4];
uniform vec4 hlslcc_mtx4x4unity_MatrixVP[4];
in vec4 in_POSITION0;
void main()
{
    vec4 p = hlslcc_mtx4x4unity_ObjectToWorld[0] * in_POSITION0.x + hlslcc_mtx4x4unity_ObjectToWorld[1] * in_POSITION0.y +
        hlslcc_mtx4x4unity_ObjectToWorld[2] * in_POSITION0.z + hlslcc_mtx4x4unity_ObjectToWorld[3];
    gl_Position = hlslcc_mtx4x4unity_MatrixVP[0] * p.x + hlslcc_mtx4x4unity_MatrixVP[1] * p.y +
        hlslcc_mtx4x4unity_MatrixVP[2] * p.z + hlslcc_mtx4x4unity_MatrixVP[3] * p.w;
}

#endif
#ifdef FRAGMENT
#version 150
#extension GL_ARB_explicit_attrib_location : require
#define PASS 0
uniform sampler2D _MainTex;
layout(location = 0) out vec4 SV_Target0;
#if PASS == 0
// The place of the first pixel in the source, the distance of two samples in pixels and nothing.
uniform vec4 _Shift;
// The size of a pixel of the source.
uniform vec4 _Texel;
void main()
{
    vec4 sum = vec4(0.0);
    for (int i = -5; i < 5; i++)
        sum += textureLod(_MainTex, (gl_FragCoord.xy + _Shift.xy + vec2(float(i) * _Shift.z)) * _Texel.xy, 0.0);
    SV_Target0 = sum * 0.1;
}
#else
uniform sampler2D _PotatoHalf;
// Steps along (1, -1) and the weight, first those of _MainTex.
uniform vec4 _Steps[24];
// How many are of _MainTex, how many there are, and the border around the picture.
uniform vec4 _Shift;
void main()
{
    ivec2 at = ivec2(gl_FragCoord.xy) + ivec2(int(_Shift.z));
    int half_ = int(_Shift.x), all = int(_Shift.y);
    vec4 sum = vec4(0.0);
    for (int i = 0; i < half_; i++) { int d = int(_Steps[i].x); sum += texelFetch(_MainTex, at + ivec2(d, -d), 0) * _Steps[i].y; }
    for (int i = half_; i < all; i++) { int d = int(_Steps[i].x); sum += texelFetch(_PotatoHalf, at + ivec2(d, -d), 0) * _Steps[i].y; }
    SV_Target0 = sum;
}
#endif
#endif
