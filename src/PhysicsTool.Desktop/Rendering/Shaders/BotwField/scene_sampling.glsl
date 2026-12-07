uniform sampler2D iceSceneColor;
uniform highp sampler2D iceSceneDepth;
uniform mat4 iceProjection,iceInvProjection;
uniform vec3 iceCamera;
uniform vec2 iceViewport;
uniform int iceSceneReady;
float iceLinearDepth(float d) {
    if(iceCamera.z>0.5)return mix(iceCamera.x,iceCamera.y,d);
    // Avoid subtracting nearly equal far-plane values at distant intersections.
    return iceCamera.x*iceCamera.y/(iceCamera.x+(1.0-d)*(iceCamera.y-iceCamera.x));
}
vec3 iceReconstruct(vec2 uv,float depth) {
    if(iceCamera.z<0.5) {
        float z=iceLinearDepth(depth);
        return vec3((uv*2.0-1.0)*vec2(iceInvProjection[0][0],iceInvProjection[1][1])*z,-z);
    }
    vec4 p=iceInvProjection*vec4(uv*2.0-1.0,depth*2.0-1.0,1.0);
    return p.xyz/p.w;
}
// Bounded screen-space reflection. Reject background, large depth jumps and
// near-camera rays; fade at the screen edge instead of stretching edge pixels.
vec4 iceReflection(vec3 origin,vec3 direction) {
    if(iceSceneReady==0)return vec4(0.0);
    float stride=clamp(-origin.z*0.007,0.18,1.5);
    vec3 previous=origin+direction*0.12;
    for(int i=0;i<32;i++) {
        vec3 current=previous+direction*stride;
        if(current.z>=-iceCamera.x)return vec4(0.0);
        vec4 clip=iceProjection*vec4(current,1.0);vec2 uv=clip.xy/clip.w*.5+.5;
        if(any(lessThan(uv,vec2(0.002)))||any(greaterThan(uv,vec2(0.998))))return vec4(0.0);
        float d=texture(iceSceneDepth,uv).r;
        float delta=-current.z-iceLinearDepth(d);
        float thickness=max(0.12,stride*1.5);
        if(d<0.999999 && delta>=0.0 && delta<thickness) {
            vec3 lo=previous,hi=current;
            for(int j=0;j<5;j++) {
                vec3 mid=(lo+hi)*.5;vec4 q=iceProjection*vec4(mid,1.0);
                vec2 st=q.xy/q.w*.5+.5;
                if(-mid.z>iceLinearDepth(texture(iceSceneDepth,st).r))hi=mid;else lo=mid;
            }
            vec4 q=iceProjection*vec4(hi,1.0);uv=q.xy/q.w*.5+.5;
            vec3 hit=iceReconstruct(uv,texture(iceSceneDepth,uv).r);
            // Reject self intersections at the water surface.
            if(distance(hit,origin)<0.3)return vec4(0.0);
            float edge=min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y));
            float confidence=smoothstep(0.0,0.08,edge)*(1.0-smoothstep(24.0,32.0,float(i)));
            return vec4(texture(iceSceneColor,uv).rgb,confidence);
        }
        previous=current;stride*=1.13;
    }
    return vec4(0.0);
}
