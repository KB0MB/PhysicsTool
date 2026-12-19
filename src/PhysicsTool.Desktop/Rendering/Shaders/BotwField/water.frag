uniform float waterTime;
uniform bool displaySrgb;
uniform bool skyPool;
uniform bool coldPool;
uniform vec3 poolSun;
uniform bool sludgePreview;
uniform int flowMapping;
uniform vec3 flowU0, flowV0, flowU1, flowV1;
uniform float selectedWater;
uniform sampler2D lavaEmission;
uniform sampler2D surfaceNormalMap;
uniform bool hasLavaEmission, hasSurfaceNormal;
in vec3 vWaterWorld;
in vec3 vWaterNormal;
in float vWaterDepth;
in float vLava;
in vec2 vWaterCurrent;
float waveHash(vec2 p) {
    return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);
}
float waveNoise(vec2 p) {
    vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);
    return mix(mix(waveHash(i),waveHash(i+vec2(1,0)),f.x),
               mix(waveHash(i+vec2(0,1)),waveHash(i+vec2(1,1)),f.x),f.y);
}
vec2 ripple(vec2 p,float frequency,float strength) {
    vec2 uv=p*frequency;
    float pixelFilter=1.0-smoothstep(0.25,1.5,max(fwidth(uv.x),fwidth(uv.y)));
    return (vec2(waveNoise(uv),waveNoise(uv+vec2(37.2,19.8)))*2.0-1.0)*strength*pixelFilter;
}
vec2 fieldRipples(vec2 p, float phase) {
    vec2 broad = texture(surfaceNormalMap,p/14.0 + vec2(37.0,-26.0)*phase).rg;
    vec2 fine = texture(surfaceNormalMap,p.yx/6.0 + vec2(-53.0,81.0)*phase).gr;
    return (broad-.5)*.30 + (fine-.5)*.16;
}
void main() {
    if(vLava>=0.5) {
        // World projection keeps the fissures continuous across liquid tiles.
        vec2 uv=vWaterWorld.xz/18.0;
        vec2 flow=vec2(0.006,-0.004)*waterTime;
        vec2 relief=hasSurfaceNormal ? texture(surfaceNormalMap,uv*1.7-flow).rg*2.0-1.0 : vec2(0);
        vec2 molten=uv+flow+relief*0.025;
        float mask=hasLavaEmission ? texture(lavaEmission,molten).r : waveNoise(molten*8.0);
        float heat=sqrt(clamp(mask,0.0,1.0));
        vec3 crust=vec3(0.21,0.021,0.008)*(1.0+0.65*relief.y);
        vec3 glow=vec3(3.8,0.92,0.055)*heat+vec3(0.0,1.1,0.32)*heat*heat*heat;
        fragmentColor=vec4(crust+glow,1.0);
        return;
    }
    // Two staggered phases reset at zero weight, so neighboring currents can
    // turn at different rates without stretching the ripples over time.
    vec2 velocity=vWaterCurrent*64.0;
    velocity*=min(1.0,4.0/max(length(velocity),0.0001));
    float a=fract(waterTime/4.0), b=fract(a+0.5);
    vec2 p=vWaterWorld.xz;
    vec2 slope;
    if (flowMapping != 0) {
        vec3 uv = vec3(flowMapping == 2 ? vWaterCurrent : p,1.0);
        vec2 first = vec2(dot(flowU0,uv),dot(flowV0,uv));
        vec2 second = vec2(dot(flowU1,uv),dot(flowV1,uv));
        if (hasSurfaceNormal)
            slope = (texture(surfaceNormalMap,first).rg-.5)*.30
                  + (texture(surfaceNormalMap,second).rg-.5)*.16;
        else
            slope = ripple(first,6.0,.072) + ripple(second,4.0,.045);
    } else if (displaySrgb && hasSurfaceNormal) {
        // Integer UV cycles over the preview clock's 4096-second wrap.
        float phase = waterTime / 4096.0;
        // Crossfade slopes, not UVs: each moving sample wraps while invisible.
        vec2 first = fieldRipples(p-velocity*(4.0*a),phase);
        vec2 second = fieldRipples(p-velocity*(4.0*b),phase);
        slope = mix(first,second,smoothstep(0.,1.,abs(2.*a-1.)));
    } else {
        if (displaySrgb && dot(velocity,velocity)<0.000001)
            p+=vec2(.13,-.09)*waterTime;
        slope=mix(ripple(p-velocity*(4.0*a),0.65,0.072),
                  ripple(p-velocity*(4.0*b)+vec2(17.0,9.0),0.95,0.065),abs(2.0*a-1.0));
    }
    if (displaySrgb && hasSurfaceNormal) {
        // Keep long wind ripples in world space even on mesh-animated currents.
        vec2 wind=texture(surfaceNormalMap,p/29.0+vec2(-19,31)*(waterTime/4096.0)).rg;
        slope = slope*2.35 + (wind-.502)*.42;
    }
    vec3 N=normalize(vWaterNormal+vec3(-slope.x,0.0,-slope.y));
    vec3 V=normalize(cameraPosition-vWaterWorld);
    if(dot(N,V)<0.0) N=-N;
    float fresnel=0.02+0.98*pow(1.0-max(dot(N,V),0.0),5.0);
    // Screen-space scene reflection with a sky fallback outside the view.
    vec3 R=reflect(-V,N);
    vec3 sky=ptLinearColor(mix(vec3(0.53,0.66,0.70),vec3(0.19,0.39,0.53),smoothstep(0.0,0.85,R.y)));
    if (skyPool)
        sky = mix(vec3(.80,.90,.97),vec3(.055,.27,.58),smoothstep(.0,.78,R.y));
    vec3 viewPos=(viewMatrix*vec4(vWaterWorld,1.0)).xyz;
    vec3 viewNormal=normalize(mat3(viewMatrix)*N);
    // Trace the broad surface normal. Ripple-scale ray changes made distant
    // reflections jump between unrelated geometry as the camera moved.
    vec3 reflectionNormal=normalize(vWaterNormal+vec3(-slope.x,0.0,-slope.y)*0.2);
    vec3 broadR=reflect(-V,reflectionNormal);
    vec4 reflection=iceReflection(viewPos+viewNormal*0.08,normalize(mat3(viewMatrix)*broadR));
    sky=mix(sky,displaySrgb?ptLinearColor(reflection.rgb):reflection.rgb,reflection.a*0.65);
    float depth=max(vWaterDepth,0.0);
    float opticalDepth=depth/max(abs(dot(normalize(vWaterNormal),V)),0.08);
    // Use visible geometry for shore intersections as well as heightmap depth.
    if(iceSceneReady!=0) {
        vec2 screenUV=gl_FragCoord.xy/iceViewport;
        float sceneDepth=texture(iceSceneDepth,screenUV).r;
        // TotK's water reads the bed behind the surface, never a nearer silhouette.
        if(sceneDepth<0.999999 && (!displaySrgb || sceneDepth>=gl_FragCoord.z)) {
            vec3 bed=iceReconstruct(screenUV,sceneDepth);
            vec3 geometricNormal=normalize(mat3(viewMatrix)*normalize(vWaterNormal));
            // The visible bed is authoritative; coarse heightfield depths can
            // underestimate the water column beside cliffs and placed meshes.
            depth=max(dot(viewPos-bed,geometricNormal),0.0);
            opticalDepth=length(viewPos-bed);
        }
    }
    if (displaySrgb && iceSceneReady!=0) {
        // The scene snapshot precedes all water draws. Refract only submerged
        // pixels; a ripple must never pull foreground geometry into the pool.
        vec2 uv = gl_FragCoord.xy/iceViewport;
        vec3 up = normalize(mat3(viewMatrix)*vWaterNormal);
        vec2 offset = (mat3(viewMatrix)*vec3(slope.x,0,slope.y)).xy;
        offset *= vec2(iceProjection[0][0],iceProjection[1][1]) *
                  min(.10,.23*opticalDepth/max(-viewPos.z,.25));
        vec2 bent = clamp(uv+offset,vec2(.001),vec2(.999));
        float d = texture(iceSceneDepth,bent).r;
        vec3 hit = iceReconstruct(bent,d);
        float below = dot(viewPos-hit,up);
        if (below <= 0.0 || d >= .999999 || hit.z > viewPos.z) bent = uv;
        vec3 bedColor = ptLinearColor(texture(iceSceneColor,bent).rgb);
        float column = max(opticalDepth,0.0);
        vec3 shallow = sludgePreview ? vec3(.48,.26,.068) : vec3(.024,.26,.255);
        vec3 deep = sludgePreview ? vec3(.205,.111,.033) : vec3(.006,.067,.106);
        vec3 body = mix(shallow,deep,1.0-exp(-depth*.19));
        vec3 transmittance = exp(-column*(sludgePreview ? vec3(.74,.88,1.27) : vec3(.39,.17,.145)));
        vec3 L = normalize(poolSun);
        float light = fieldVisibility(vWaterWorld,normalize(vWaterNormal),L);
        float sun = max(dot(N,L),0.0)*sunIntensity*light;
        if (coldPool && !sludgePreview) {
            // Pale suspended ice scatters light before the bed disappears.
            body = mix(vec3(.71,.90,.96),vec3(.33,.62,.77),1.-exp(-depth*.17));
            body += vec3(.09,.08,.07)*smoothstep(.035,.14,length(slope));
            transmittance = exp(-column*vec3(1.05,.82,.66));
        } else if (skyPool) {
            body = mix(vec3(.05,.52,.50),vec3(.008,.175,.265),1.-exp(-depth*.22));
            transmittance = exp(-column*vec3(.36,.14,.103));
        }
        if (skyPool && hasSurfaceNormal) {
            // Project moving caustics onto the actual refracted bed, not
            // the camera-facing water surface or the clouds behind it.
            float hitDepth = texture(iceSceneDepth,bent).r;
            vec3 delta = transpose(mat3(viewMatrix))*(iceReconstruct(bent,min(hitDepth,.999999))-viewPos);
            // Move the pattern away from the sun with depth. Keep it fixed
            // to the submerged stone when the camera moves.
            vec2 bed = p + delta.xz - delta.y*L.xz*.42;
            vec2 phase = vec2(53.,-41.)*(waterTime/4096.);
            vec2 wave = texture(surfaceNormalMap,bed/9.+phase).rg-.5;
            vec2 crossWave = texture(surfaceNormalMap,bed.yx/6.-phase.yx).gr-.5;
            float focus = abs(wave.x+crossWave.y+.38*(wave.y-crossWave.x));
            float width = clamp(fwidth(focus),.002,.08);
            float caustic = 1.-smoothstep(.002,.012+width,focus);
            float crossing = 1.-smoothstep(.002,.014+width,abs(wave.y-crossWave.x));
            float reach = smoothstep(.02,.45,-delta.y)*(1.-smoothstep(2.,8.,-delta.y));
            if (hitDepth < .999999)
                bedColor += vec3(.19,.34,.32) * sun * reach * caustic * (.48+.85*crossing) * (.018/(.018+width));
        }
        vec3 scatter = body*(.62+.14*light+.29*sun);
        vec3 color = mix(scatter,bedColor,transmittance);
        float facing = clamp(dot(N,V),0.0,1.0);
        float mirror = .07+.78*pow(1.0-facing,3.5);
        if (skyPool) {
            // Broad skylight across the troughs, with thin sunlit facets on
            // the crests. Filter subpixel facets at distant island scales.
            float rough = clamp(length(fwidth(p))*.5,0.,1.);
            float crest = smoothstep(.024,.135,dot(slope,L.xz))*(1.-rough);
            mirror = .115+.68*pow(1.-facing,3.)+.10*crest;
            color += vec3(.32,.48,.49)*sun*crest*(.22+.78*pow(max(0.,dot(R,L)),12.));
        }
        color = mix(color,sky,mirror*(sludgePreview ? .57 : 1.0));
        float sparkle = max(dot(R,L),0.0);
        color += vec3(1.,.94,.78)*sun*(.10*pow(sparkle,36.)+.85*pow(sparkle,320.));
        // Narrow broken ripples where any opaque surface intersects the water.
        float edge = max(0.,depth + .7*slope.x + .5*slope.y);
        float front = .16 + .085*sin(dot(p,vec2(.91,.6))-waterTime*1.4);
        // A shallow, level floor isn't breaking surf. Estimate bed slope from
        // neighbouring depths relative to the size of a pixel on the water.
        float grade = length(vec2(dFdx(depth),dFdy(depth))) / max(length(fwidth(p)),.0001);
        float foam = (1.-smoothstep(.025,.115,abs(edge-front))) * smoothstep(.025,.22,grade);
        foam *= (.18+.24*smoothstep(-.05,.045,slope.y))*(.65+.35*light);
        if (skyPool) {
            float phase = 6.2831853*(waterTime/4096.);
            float pulse = .5+.5*sin(13.*edge-1120.*phase+2.5*slope.x);
            float contact = (1.-smoothstep(.05,.54,edge))*smoothstep(.06,.42,grade);
            foam += contact*(.12+.32*pulse)*smoothstep(-.04,.035,slope.x+slope.y);
        }
        color = mix(color,sludgePreview ? vec3(.94,.51,.16) : vec3(.62,.85,.81),foam);
        vec3 srgb = mix(12.92*color,1.055*pow(max(color,vec3(0)),vec3(1.0/2.4))-.055,step(vec3(.0031308),color));
        float shore = flowMapping == 0 ? smoothstep(.02,.82,1.+vLava) : clamp(1.+vLava,0.,1.);
        float cover = smoothstep(.005,.30,depth)*shore;
        fragmentColor=vec4(mix(srgb,vec3(1.,.65,.12),selectedWater*.45),cover);
        return;
    }
    vec3 water=ptLinearColor(mix(vec3(0.16,0.40,0.36),vec3(0.035,0.18,0.24),1.0-exp(-depth*0.12)));
    // The dirty park water's p_const_color1 is linear (0.05, 0.03, 0.005).
    if(sludgePreview) water=vec3(.05,.03,.005)*mix(8.0,2.6,1.0-exp(-depth*.18));
    float diffuse=0.83+0.17*sunIntensity*max(dot(N,normalize(vec3(0.3,0.7,0.6))),0.0);
    vec3 color=mix(water*diffuse,sky,fresnel);
    vec3 H=normalize(V+normalize(vec3(0.3,0.7,0.6)));
    color+=ptLinearColor(vec3(0.65,0.62,0.52))*pow(max(dot(N,H),0.0),64.0)*0.18*sunIntensity;
    float shore=(1.0-smoothstep(0.05,0.65,depth))*smoothstep(0.0,0.06,depth);
    float crest=0.5+0.5*sin(depth*14.0-waterTime*1.7+sin(vWaterWorld.x*0.7+vWaterWorld.z*0.9));
    color=mix(color,ptLinearColor(vec3(0.67,0.77,0.72)),shore*crest*0.24);
    float opacity=1.0-exp(-opticalDepth*(sludgePreview?.8:.32));
    opacity=1.0-(1.0-opacity)*(1.0-fresnel);
    opacity*=smoothstep(0.0,0.08,depth);
    if(displaySrgb) color=mix(12.92*color,1.055*pow(max(color,vec3(0)),vec3(1.0/2.4))-0.055,step(vec3(0.0031308),color));
    fragmentColor=vec4(mix(color,vec3(1.0,.65,.12),selectedWater*.45),opacity*clamp(1.0+vLava,0.0,1.0));
}
