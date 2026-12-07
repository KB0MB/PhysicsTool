precision highp sampler2DArray;
uniform sampler2DArray texTerrain;
uniform sampler2DArray texTerrainDetail;
uniform bool hasTerrainDetail;
uniform sampler2D terrainMaterials;
uniform bool ptContact;
uniform bool ptCapture;
uniform highp sampler2D ptTileSurface;
uniform highp sampler2D ptGroundColor;
uniform float ptFovScale;
uniform vec3 materialConfig[88];
in vec2 vGridUv;
in vec3 vWorldPosition;
in vec3 vWorldNormal;
in vec3 vNormal;

// World-space projection keeps texture density consistent between terrain LODs.
vec2 normalSlope(vec2 encoded) {
    // Same signed XY convention as the supplied BOTW Surface.glsl.
    vec2 xy=encoded*2.00787401-1.00787401;
    return xy / max(sqrt(max(1.0-dot(xy,xy),0.0)),0.45);
}
vec4 surface(int id, vec3 axes, vec3 dx, vec3 dy, out vec3 slope) {
    vec3 config = materialConfig[clamp(id, 0, 87)];
    vec2 scale = config.yz * 1.6;
    vec4 color = vec4(0.0);
    slope=vec3(0.0);
    if(axes.x > 0.001) {
        vec3 uv=vec3(vWorldPosition.zy*scale,config.x);
        color+=axes.x*textureGrad(texTerrain,uv,dx.zy*scale,dy.zy*scale);
        if(hasTerrainDetail) {
            vec3 cmb=textureGrad(texTerrainDetail,uv,dx.zy*scale,dy.zy*scale).rgb;
            color.a+=axes.x*(cmb.b-1.0);
            vec2 n=normalSlope(cmb.rg);
            slope+=axes.x*vec3(0.0,n.y,n.x);
        }
    }
    if(axes.y > 0.001) {
        vec3 uv=vec3(vWorldPosition.xz*scale,config.x);
        color+=axes.y*textureGrad(texTerrain,uv,dx.xz*scale,dy.xz*scale);
        if(hasTerrainDetail) {
            vec3 cmb=textureGrad(texTerrainDetail,uv,dx.xz*scale,dy.xz*scale).rgb;
            color.a+=axes.y*(cmb.b-1.0);
            vec2 n=normalSlope(cmb.rg);
            slope+=axes.y*vec3(n.x,0.0,n.y);
        }
    }
    if(axes.z > 0.001) {
        vec3 uv=vec3(vWorldPosition.xy*scale,config.x);
        color+=axes.z*textureGrad(texTerrain,uv,dx.xy*scale,dy.xy*scale);
        if(hasTerrainDetail) {
            vec3 cmb=textureGrad(texTerrainDetail,uv,dx.xy*scale,dy.xy*scale).rgb;
            color.a+=axes.z*(cmb.b-1.0);
            vec2 n=normalSlope(cmb.rg);
            slope+=axes.z*vec3(n.x,n.y,0.0);
        }
    }
    if(!hasTerrainDetail) color.a=0.0;
    return color;
}
void main() {
    if(ptContact) {
        ivec2 pixel=ivec2(gl_FragCoord.xy);
        vec4 rock=texelFetch(ptGroundColor,pixel,0);
        // Only the nearest rock that actually shaded a contact writes this marker.
        // Testing it avoids repeating the decision against quantized snapshot depth.
        if(rock.a<0.0) fragmentColor=vec4(rock.rgb,1.0);
        else {
            vec3 base,N; float gloss,rate;
            ptUnpackTile(texelFetch(ptTileSurface,pixel,0),base,N,gloss,rate);
            fragmentColor=vec4(ptTerrainLight(base,N,gloss,vWorldPosition),1.0);
        }
        return;
    }
    ivec2 last = textureSize(terrainMaterials, 0) - 1;
    vec2 coord = clamp(vGridUv, 0.0, 1.0) * vec2(last);
    ivec2 lo = ivec2(floor(coord)), hi = min(lo + 1, last);
    vec2 f = fract(coord);
    vec4 cells[4];
    cells[0] = texelFetch(terrainMaterials, lo, 0);
    cells[1] = texelFetch(terrainMaterials, ivec2(hi.x,lo.y), 0);
    cells[2] = texelFetch(terrainMaterials, ivec2(lo.x,hi.y), 0);
    cells[3] = texelFetch(terrainMaterials, hi, 0);
    float factors[4];
    factors[0]=(1.0-f.x)*(1.0-f.y); factors[1]=f.x*(1.0-f.y);
    factors[2]=(1.0-f.x)*f.y; factors[3]=f.x*f.y;
    int ids[8]; float weights[8];
    for(int i=0;i<4;i++) {
        ids[2*i]=int(cells[i].r*255.0+0.5); ids[2*i+1]=int(cells[i].g*255.0+0.5);
        weights[2*i]=factors[i]*(1.0-cells[i].b); weights[2*i+1]=factors[i]*cells[i].b;
    }
    // Merge repeated materials before sampling; uniform terrain needs one sample.
    for(int i=0;i<8;i++) for(int j=0;j<i;j++) if(ids[i]==ids[j]) {weights[j]+=weights[i];weights[i]=0.0;break;}
    vec3 axes=pow(abs(normalize(vWorldNormal)),vec3(4.0));
    axes/=max(axes.x+axes.y+axes.z,0.00001);
    vec3 dx=dFdx(vWorldPosition),dy=dFdy(vWorldPosition);
    fragmentColor=vec4(0.0);
    vec3 slope=vec3(0.0);
    float detailFade=1.0-smoothstep(150.0,450.0,length(cameraPosition-vWorldPosition));
    for(int i=0;i<8;i++) if(weights[i]>0.0) {
        vec3 detail;
        fragmentColor+=weights[i]*surface(ids[i],axes,dx,dy,detail);
        slope+=weights[i]*detail;
    }
    vec3 N=normalize(vWorldNormal);
    // Project the blended detail into the actual surface tangent plane. A flat
    // normal map leaves the stitched terrain normals exactly unchanged.
    N=normalize(N+0.65*detailFade*(slope-N*dot(slope,N)));
    vec3 base=fragmentColor.rgb;
    float gloss=clamp(fragmentColor.a,0.0,1.0);
    if(ptCapture) {
        vec3 n=normalize(vWorldNormal);
        vec3 ray=normalize(vWorldPosition-cameraPosition);
        float z=-(viewMatrix*vec4(vWorldPosition,1.0)).z;
        float slopeScale=(9.0-8.0*clamp(1.0+dot(n,ray),0.0,1.0))*(5.0/3.0);
        float distScale=min(slopeScale,20.0/max(z*ptFovScale,0.0001));
        float rate=mix(distScale,slopeScale,pow(clamp(n.y*1.25,0.0,1.0),4.0));
        fragmentColor=ptPackTile(base,N,gloss,rate,gl_FragCoord.z);
    } else {
        fragmentColor=vec4(ptTerrainLight(base,N,gloss,vWorldPosition),1.0);
    }
}
