#version 330 core
uniform sampler2D sceneDepth, cloudPattern;
uniform sampler2D cloudImage, cloudDetail;
uniform bool impostor;
uniform mat4 zone[32];
uniform float strength[32], time;
uniform int zoneCount;
uniform vec3 eye, sun;
uniform vec2 projection;
in vec3 exitPoint, worldRay;
flat in vec3 origin;
flat in float singlePuff;
flat in vec2 cloudView;
out vec4 color;

vec4 cloudTile(vec2 cell,vec2 uv) {
    return texture(cloudImage,(vec2(mod(cell.x,16.),cell.y)+clamp(uv,.025,.975))/16.);
}

float clearFactor(vec3 p) {
    float coverage = 1.;
    for (int i=0; i<zoneCount; i++) {
        vec3 q = abs((zone[i]*vec4(p,1.)).xyz);
        float edge = max(max(q.x,q.y),q.z);
        coverage *= 1.-strength[i]*(1.-smoothstep(.36,.58,edge));
    }
    return coverage;
}

float pattern(vec3 p) {
    vec2 stepUV = vec2(.37,.61);
    vec2 uv = p.xz+floor(p.y)*stepUV;
    return mix(textureLod(cloudPattern,uv,1.).a,textureLod(cloudPattern,uv+stepUV,1.).a,
               smoothstep(0.,1.,fract(p.y)));
}

void main() {
    if (impostor) {
        float depth=1./gl_FragCoord.w;
        float fade=smoothstep(.22,.82,depth/max(origin.y,origin.z))*(1.-smoothstep(1550.,2500.,depth));
        if (fade<.001) discard;
        float z=texelFetch(sceneDepth,ivec2(gl_FragCoord.xy),0).r;
        if (z<1.) fade*=smoothstep(0.,min(32.,origin.z*.37),projection.y/(2.*z-1.+projection.x)-depth);
        vec2 uv=exitPoint.xy*vec2(1.13,-1.13)+.5;
        float grain=texture(cloudDetail,uv*1.7+origin.x+vec2(-.013,.006)*time).r;
        uv+=(grain-.5)*.035;
        vec2 cell=floor(cloudView), blend=fract(cloudView);
        vec4 cloud=mix(mix(cloudTile(cell,uv),cloudTile(cell+vec2(1,0),uv),blend.x),
                       mix(cloudTile(cell+vec2(0,1),uv),cloudTile(cell+vec2(1),uv),blend.x),blend.y);
        float light=clamp(.12+.84*cloud.r+.15*dot(sun,normalize(worldRay))+.14*(grain-.5),0.,1.);
        vec3 tint=mix(vec3(.49,.65,.83),vec3(1.,.998,.97),light);
        float shape=1.-smoothstep(.62,1.,exitPoint.z);
        color=vec4(tint,.78*cloud.a*shape*fade*clearFactor(eye+worldRay));
        return;
    }
    // Ray parameter 1 is the proxy box exit. Solve in local space for the
    // ellipsoid chord, then shorten it at the first visible scene surface.
    vec3 dir = exitPoint-origin;
    float a = max(dot(dir,dir),1.e-9);
    float b = -dot(dir,exitPoint);
    float disc = b*b-a*(dot(exitPoint,exitPoint)-1.);
    if (disc<=0.) discard;
    float start = max(0.,1.+(b-sqrt(disc))/a);
    float end = min(1.,1.+(b+sqrt(disc))/a);
    float z = texelFetch(sceneDepth,ivec2(gl_FragCoord.xy),0).r;
    if (z<1.) end = min(end,gl_FragCoord.w*projection.y/(2.*z-1.+projection.x));
    if (end<=start) discard;

    float distanceToExit = length(worldRay);
    float size = (end-start)*distanceToExit;
    int steps = int(clamp(6.+size/18.,6.,24.));
    float stride = (end-start)/float(steps);
    float jitter = fract(52.982*fract(dot(gl_FragCoord.xy,vec2(.06711056,.00583715))));
    vec2 wind = vec2(-25.,13.)*(time/4096.);
    vec3 ray = normalize(worldRay);
    float silver = pow(max(0.,dot(ray,sun)),6.);
    vec4 fog = vec4(0.);
    for (int i=0; i<steps; i++) {
        float t = start+(float(i)+jitter)*stride;
        vec3 p = eye+worldRay*t;
        vec3 q = exitPoint+dir*(t-1.);
        vec3 uv = p/mix(vec3(404.,73.,404.),vec3(135.,27.,135.),singlePuff);
        vec3 flow = vec3(wind.x,0.,wind.y);
        float billow = pattern(uv+flow);
        float detail = pattern(uv*2.53+billow*.12+flow*vec3(2.,0.,3.));
        float noise = .69*billow+.31*detail;
        float mass = smoothstep(.48,.93,noise+.13-.28*dot(q,q)
            +singlePuff*(.36+.16*(detail-.5)));
        if (mass<=0.) continue;
        float density = mass*(1.-smoothstep(.42,1.,dot(q,q)))*clearFactor(p);
        float depth = t*distanceToExit;
        float tau = density*stride*distanceToExit*mix(.014,.115,singlePuff)*smoothstep(6.,55.,depth);
        float alpha = 1.-exp(-tau);
        float diffuse = clamp(.56+.4*q.y+.17*dot(sun,q)+.64*(detail-billow)
            +singlePuff*(.22*q.y+.15*dot(sun,q)-.09),0.,1.);
        vec3 rgb = mix(vec3(.50,.65,.81),vec3(1.,.997,.965),diffuse);
        rgb += vec3(.24,.21,.14)*silver*(1.-mass*.65);
        fog += (1.-fog.a)*alpha*vec4(rgb,1.);
        if (fog.a>.99) break;
    }
    color = vec4(fog.rgb/max(.0001,fog.a),fog.a);
}
