#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aAlbedoUv;
layout(location = 3) in vec2 aSpmUv;
layout(location = 4) in vec2 aNormalUv;
layout(location = 5) in vec2 aAmbientOcclusionUv;
layout(location = 7) in vec4 aTangent;
layout(location = 8) in vec4 aVertexColor;
uniform mat4 uMvp;
uniform int totkCoplanarSeal;
uniform int totkKorok;
uniform vec2 ptKorokProjection;
uniform int totkWhirlpool;
uniform int totkWindSurface;
uniform float ptMaterialTime;
uniform vec3 ptWhirlCenter;
uniform vec3 uViewDirection;
out vec2 f_raw_texcoord0;
out vec2 f_raw_texcoord1;
out vec2 f_raw_texcoord2;
out vec2 f_raw_texcoord3;
out vec3 normal;
out vec3 objectPosition;
out vec3 tangent;
out vec3 bitangent;
out vec4 vertexColor;
void main()
{
    vec3 position = aPosition;
    if (totkWindSurface == 4) {
        // Front and frost backing have different vertex paint but share
        // the same strip UVs. Pin both spars; only the span billows.
        float drop = clamp(aAlbedoUv.y * 1.5,0.,1.);
        float phase = ptMaterialTime * (6.2831853 * 1200. / 4096.) - drop * 4.8;
        vec3 billow = aNormal;
        // Keep both faces moving together even if the normals are reversed.
        if (dot(billow,vec3(.85,0.,.53)) < 0.) billow = -billow;
        float freeSpan = 4.*drop*(1.-drop);
        position += billow * freeSpan * (.23 + .18*sin(phase) + .07*sin(phase*2.+aAlbedoUv.x));
    }
    // The funnel ends in an open ring. Close only its last two bands
    // in the preview so the undisplaced lake cannot show through the throat.
    if (totkWhirlpool != 0)
        position.xz = mix(ptWhirlCenter.xz,position.xz,smoothstep(.11,.21,aVertexColor.g));
    gl_Position = uMvp * vec4(position, 1.0);
    // Keep millimetre-separated leaf and eye surfaces in the same projection.
    // Computing Z from W avoids cancellation at large map coordinates.
    if (totkKorok != 0 && ptKorokProjection.y != 0. && gl_Position.w > .02) {
        float bias = totkKorok == 2 ? .009 : totkKorok == 4 ? .005 : 0.;
        gl_Position.z = ptKorokProjection.y * (gl_Position.w / (gl_Position.w - bias))
            - ptKorokProjection.x * gl_Position.w;
    }
    // Relief and shrine seals sit within millimetres of stone. Bias depth, not the silhouette.
    if (totkCoplanarSeal != 0) {
        vec4 closer = gl_Position + uMvp * vec4(0.012 * uViewDirection, 0.0);
        if (min(closer.w, gl_Position.w) > 0.0)
            gl_Position.z = (closer.z / closer.w) * gl_Position.w;
    }
    normal = normalize(aNormal);
    objectPosition = position;
    tangent = normalize(aTangent.xyz);
    bitangent = cross(normal, tangent) * aTangent.w;
    f_raw_texcoord0 = aAlbedoUv;
    f_raw_texcoord1 = aSpmUv;
    f_raw_texcoord2 = aNormalUv;
    f_raw_texcoord3 = aAmbientOcclusionUv;
    vertexColor = aVertexColor;
}
