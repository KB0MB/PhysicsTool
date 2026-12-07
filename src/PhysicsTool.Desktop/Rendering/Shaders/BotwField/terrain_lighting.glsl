// Field lighting uses world space here; all dot products and cube lookups use
// the same directions as the native mesh material's view-space evaluation.
uniform sampler2D ptAnalyzed;
uniform samplerCube cGSys07_CubeEnvMap;
uniform vec3 ptSun;
uniform float ptExposure;
uniform struct TerrainEnvironment { vec4 cHemiSkyColor; vec4 cLightColor; } env;
const struct TerrainScene {float uking_dynamic_base_light_change_ratio; float uking_dynamic_cloud_ratio;} sceneMat=TerrainScene(1.0,1.0);
struct FogTerms {float unused;};
#define uking_material_behave 0
#include "Lighting.glsl"
vec3 ptTerrainLight(vec3 base,vec3 N,float gloss,vec3 worldPos) {
    vec3 V=normalize(worldPos-cameraPosition);
    LightInput li;
    li.N=N; li.V=V; li.Ls=-ptSun; li.Hs=normalize(V-ptSun);
    li.worldN=N; li.worldR=reflect(V,N);
    li.NdotV=dot(V,N); li.NdotL=max(dot(ptSun,N),0.0);
    li.volumeMask=vec2(0); li.sky=1.0; li.shadow=1.0;
    li.farFade=clamp(-(viewMatrix*vec4(worldPos,1)).z*0.01-0.5,0.0,1.0);
    vec4 analysis=textureLod(ptAnalyzed,vec2(0.125,0),0.0);
    vec3 ambient=textureLod(ptAnalyzed,vec2((3.0-0.5*N.y)/12.0,0),0.0).rgb;
    return ptExposure*CalcLighting(Surface(base,gloss,0.0,0.0),li,FogTerms(0.0),vec3(0),analysis,ambient);
}
