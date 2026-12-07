// A 32-bit float represents each pair of 12-bit integers exactly. Store display
// albedo, an octahedral normal, coverage rate and unrounded window depth using
// one fragment sampler (some native materials already use the other fifteen).
float ptPair(vec2 v) {
    vec2 i=floor(clamp(v,0.0,1.0)*4095.0+0.5);
    return i.x*4096.0+i.y;
}
vec2 ptUnpair(float v) { return vec2(floor(v/4096.0),mod(v,4096.0))/4095.0; }
vec2 ptSign(vec2 v) { return mix(vec2(-1),vec2(1),step(vec2(0),v)); }
vec4 ptPackTile(vec3 base,vec3 N,float gloss,float rate,float depth) {
    vec3 displayBase=mix(12.92*base,1.055*pow(max(base,vec3(0)),vec3(1.0/2.4))-0.055,step(vec3(0.0031308),base));
    vec3 rgb=floor(clamp(displayBase,0.0,1.0)*255.0+0.5);
    vec2 oct=N.xy/(abs(N.x)+abs(N.y)+abs(N.z));
    if(N.z<0.0) oct=(1.0-abs(oct.yx))*ptSign(oct);
    return vec4(dot(rgb,vec3(65536,256,1)),ptPair(vec2(gloss,rate/15.0)),ptPair(oct*0.5+0.5),depth);
}
void ptUnpackTile(vec4 s,out vec3 base,out vec3 N,out float gloss,out float rate) {
    vec2 br=ptUnpair(s.y);
    gloss=br.x;
    base=ptLinearColor(vec3(floor(s.x/65536.0),mod(floor(s.x/256.0),256.0),mod(s.x,256.0))/255.0);
    vec2 xy=ptUnpair(s.z)*2.0-1.0;
    N=vec3(xy,1.0-abs(xy.x)-abs(xy.y));
    if(N.z<0.0) N.xy=(1.0-abs(N.yx))*ptSign(N.xy);
    N=normalize(N);
    rate=br.y*15.0;
}
float ptGroundWeight(float rockDepth, float terrainDepth, vec2 projection, float rate) {
    float rd = (rockDepth * 2.0 - 1.0) + projection.x;
    float td = (terrainDepth * 2.0 - 1.0) + projection.x;
    // Difference of reconstructed eye depths, without subtracting two large distances.
    return clamp((terrainDepth-rockDepth)*(2.0*projection.y)*rate/(rd*td),0.0,1.0);
}
