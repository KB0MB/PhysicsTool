#if PT_GROUND_MATERIAL
uniform sampler2D ptTileSurface;
uniform vec4 ptGroundProjection;
bool ptHasContact=false;
float ptTileWeight=0.0;
float ptTileGloss=0.0;
void ptBlendGround(inout SurfaceData sd) {
    if (ptGroundProjection.w==0.0) return;
    ivec2 p=ivec2(gl_FragCoord.xy);
    vec4 tile=texelFetch(ptTileSurface,p,0);
    float td=tile.a;
    if(td>=1.0 || td>gl_FragCoord.z) return;
    vec3 base,terrainN; float rate;
    ptUnpackTile(tile,base,terrainN,ptTileGloss,rate);
    float w=ptGroundWeight(gl_FragCoord.z,td,ptGroundProjection.xy,rate);
    if(w>=1.0) return; // Fully covered by the later terrain draw.
    ptTileWeight=w;
    ptHasContact=true;
    sd.albedo=mix(sd.albedo,base,w);
    vec3 mixedN=mix(sd.N,MulRowsDir(context.cView,terrainN),w);
    if(dot(mixedN,mixedN)>1e-8) sd.N=normalize(mixedN);
    sd.NdotV=dot(sd.V,sd.N);
    sd.NdotV1=Saturate(sd.NdotV+1.0);
}
#endif
