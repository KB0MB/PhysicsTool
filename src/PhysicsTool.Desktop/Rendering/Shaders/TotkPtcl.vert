#version 330 core
in vec4 aPosition, aVertexColor;
in vec2 aAlbedoUv;
uniform mat4 camera, world, orient;
uniform vec3 portalEye;
uniform vec3 rightAxis, upAxis, translation, size, radius, velocity;
uniform vec3 primary, secondary;
uniform sampler2D positionMap, motionMap;
uniform int kind, count, shape, colorCount, alphaCount, scaleCount;
uniform bool hasPath;
uniform bool meshSprite, droplets;
uniform vec3 gravity, launch, volume;
uniform float layerSeed;
out vec2 spriteSeed;
uniform vec4 colors[8], opacity[8], sizes[8];
uniform float time, life;
out vec2 uv;
out vec4 particle;
out float ramp;
out vec3 worldPoint;
const float tau = 6.28318531;
const int aura=0, strand=1, distant=2, sparks=3, dust=4, warp=5, mark=6, letters=7, gateDust=8;

vec3 sampleKeys(vec4 keys[8], int n, vec3 base, float t) {
    if (n==0) return base;
    vec4 a=keys[0];
    for (int k=1;k<n;k++) {
        vec4 b=keys[k];
        if (b.w>=t) return mix(a.xyz,b.xyz,clamp((t-a.w)/max(.00001,b.w-a.w),0.,1.));
        a=b;
    }
    return a.xyz;
}

vec3 scatter(float seed) {
    vec3 x=fract(seed*vec3(.1323,.1057,.0971));
    x+=dot(x,x.zyx+19.49);
    return fract((x.xxy+x.yzz)*x.zyx);
}

vec4 track(sampler2D path,float frame,int row) {
    ivec2 dims=textureSize(path,0);
    row=clamp(row,0,dims.y-1);
    int x=int(floor(frame))%dims.x;
    return mix(texelFetch(path,ivec2(x,row),0),
               texelFetch(path,ivec2((x+1)%dims.x,row),0),fract(frame));
}

mat2 spin(float a) {
    float c=cos(a), s=sin(a);
    return mat2(c,s,-s,c);
}

const int impact=11, mist=12, spray=13, plume=14;
const int stoneGlow=15, stoneRing=16, stoneDust=17;
const int rootGlow=18, rootAura=19, rootStripe=20, rootFall=21, rootCircle=22, rootRing=23, rootLine=24, rootMark=25;
const int miasmaSmoke=26, miasmaCrawl=27, miasmaAsh=28, miasmaSpark=29;
const int darkMist=30, paleMist=31, furnace=32, furnaceChip=33, castleHaze=34, castleAsh=35, castleSpark=36;
uniform vec4 sources[64];
uniform vec3 eye;

const int lavaHaze=37, lavaSmoke=38, lavaEmber=39, torchSpark=40;
void thermal(float frame) {
    vec4 origin=sources[gl_InstanceID/count];
    vec3 center=(world*vec4(origin.xyz,1.)).xyz;
    bool torch=origin.w>=2., cascade=origin.w>=1. && !torch;
    bool spark=kind>=lavaEmber;
    float seed=fract(origin.w)*127.+dot(origin.xyz,vec3(.37,.13,.19));
    float d=distance(center,eye);
    // Keep the low-frequency veil sparse. Stable source selection avoids
    // shimmer as batches enter the frustum.
    if (d>(spark ? 76. : 155.) ||
        (kind==lavaSmoke && !torch && fract(seed)>(cascade ? .42 : .18)) ||
        (kind==lavaHaze && fract(seed*.73)>.35)) {
        gl_Position=vec4(2.,2.,2.,1.);
        return;
    }
    float id=float(gl_InstanceID%count);
    float clock=frame/life+(id+.5)/float(count)+fract(seed);
    float age=fract(clock);
    vec3 rnd=scatter(seed+id+floor(clock)*float(count));
    float angle=tau*rnd.x;
    vec2 drift=vec2(cos(angle),sin(angle));
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    float alpha=smoothstep(0.,.12,age)*(1.-smoothstep(.59,1.,age));
    if (spark) {
        float lift=(torch ? 2.3 : 4.9)*(.42+rnd.y);
        center.y+=.09+lift*age*(1.24-.24*age);
        center.xz+=drift*(torch ? .26 : .9)*(.37+age*1.9)+
            vec2(sin(age*7.+angle),cos(age*5.+angle))*.17*age;
        plane=spin(.44*sin(age*7.+angle))*(plane*size.xy*(1.4+rnd.z)*(.98-.52*age));
        alpha*=1.-smoothstep(34.,76.,d);
    } else {
        bool smoke=kind==lavaSmoke;
        float extent=smoke ? size.x*(torch ? .35 : 1.)*(.42+.82*age) : size.x*.26;
        center.y+=smoke ? .3+age*(torch ? 3.9 : 8.) : translation.y+.8*age;
        center.xz+=drift*(torch ? .18 : .68)*age+vec2(.83,.32)*age*age*(torch ? .82 : 2.6);
        plane=spin((rnd.z-.5)*.72+age*.25)*(plane*extent*vec2(1.,smoke ? 1.38 : .42));
        alpha*=1.-smoothstep(88.,155.,d);
    }
    worldPoint=center+rightAxis*plane.x+upAxis*plane.y;
    spriteSeed=rnd.xy;
    ramp=age;
    particle=vec4(sampleKeys(colors,colorCount,primary,age),alpha);
    gl_Position=camera*vec4(worldPoint,1.);
}

void gloom(float frame) {
    vec4 source=sources[gl_InstanceID/count];
    vec3 center=(world*vec4(source.xyz,1.)).xyz;
    float seed=source.w*137.+dot(world[3].xyz,vec3(.051,.026,.074))+float(kind)*.43;
    float clock=frame/life+(float(gl_InstanceID%count)+.5)/float(count)+fract(seed);
    float age=fract(clock);
    vec3 rnd=scatter(seed+float(gl_InstanceID%count)+floor(clock)*float(count));
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    vec2 extent=size.xy*sampleKeys(sizes,scaleCount,vec3(1.),age).xy;
    float a=tau*rnd.x;
    vec2 direction=vec2(cos(a),sin(a));
    float alpha=smoothstep(0.,.12,age)*(1.-smoothstep(.55,1.,age));
    float d=distance(center,eye);
    if (kind==miasmaAsh || kind==miasmaSpark) {
        center.xz+=direction*(.22+1.55*rnd.y+age*.65)+.19*sin(vec2(3.,4.)*age+a);
        center.y+=.14+age*(1.15+2.6*rnd.z);
        plane=spin(a+age*3.)*(plane*extent)*(.95+.85*rnd.z);
        alpha*=1.-smoothstep(33.,76.,d);
    } else {
        float rise=kind==miasmaSmoke ? .49+age*2.28 : .26+.46*age;
        center.y+=rise;
        center.xz+=direction*(.14+age*.65);
        plane*=extent*vec2(kind==miasmaSmoke ? .81 : 1.3,kind==miasmaSmoke ? 1.24 : .62);
        alpha*=1.-smoothstep(85.,155.,d);
        alpha*=.65+.35*sampleKeys(opacity,alphaCount,vec3(1.),age).x;
    }
    worldPoint=center+rightAxis*plane.x+upAxis*plane.y;
    ramp=age;
    spriteSeed=rnd.xy;
    particle=vec4(sampleKeys(colors,colorCount,primary,age),alpha);
    gl_Position=camera*vec4(worldPoint,1.);
}

void lightroot(float frame,float index) {
    float seed=dot(world[3].xyz,vec3(.037,.071,.017));
    float clock=frame/life+(index+.5)/float(count)+fract(seed);
    float age=fract(clock);
    vec3 center=(world*vec4(translation,1.)).xyz;
    float scale=length(world[0].xyz);
    vec3 extent=size*sampleKeys(sizes,scaleCount,vec3(1.),age);
    float alpha=sampleKeys(opacity,alphaCount,vec3(1.),age).x;
    ramp=age;
    if (kind==rootFall || kind==rootCircle || kind==rootGlow) {
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        vec3 rnd=scatter(seed+index+floor(clock)*float(count));
        vec2 plane=(uv-.5)*extent.xy;
        if (kind!=rootGlow) {
            float a=tau*rnd.x;
            alpha*=smoothstep(0.,.11,age)*(1.-smoothstep(.74,1.,age));
            plane=spin(a+age*2.)*plane*1.42;
            if (kind==rootCircle) {
                float turn=a+age*.87;
                vec2 ring=vec2(cos(turn),sin(turn))*radius.xy*(.78+.42*rnd.z);
                plane+=ring;
            } else {
                center.xz+=vec2(cos(a),sin(a))*radius.xz*sqrt(rnd.y)+.15*sin(a+age*vec2(8.,5.));
                center.y-=scale*age*(translation.y-1.)*(.75+.25*rnd.z);
            }
        }
        worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*scale;
    } else {
        vec3 p=aPosition.xyz*extent;
        uv=aAlbedoUv;
        spriteSeed=aVertexColor.rg;
        if (kind==rootAura || kind==rootStripe) {
            // Keep the column upright. Its authored ribbon is offset from
            // the centre, so rotate around the root, not the ribbon itself.
            p.xz=spin(time*.39+seed+tau*index/float(count))*p.xz;
            worldPoint=center+mat3(world)*p;
        } else {
            spriteSeed=aPosition.xy*2.;
            if (kind!=rootMark) p.xy=spin(time*(kind==rootRing ? -.32 : .24))*p.xy;
            worldPoint=center+(rightAxis*p.x+upAxis*p.y)*scale;
        }
    }
    particle=vec4(sampleKeys(colors,colorCount,primary,age),alpha);
    gl_Position=camera*vec4(worldPoint,1.);
}

void waterfall(float frame,float index) {
    float seed=layerSeed+dot(world[3].xyz,vec3(.074,.029,.145));
    float clock=frame/life+(index+.5)/float(count)+fract(seed);
    float age=fract(clock);
    float ticks=age*life;
    vec3 rnd=scatter(index+seed+floor(clock)*float(count));
    vec3 variation=scatter(index+seed+floor(clock)*float(count)+173.);
    spriteSeed=variation.xy;
    // Distribute the active population across the authored line or swept ellipse.
    float u=fract(index*.618034+seed+(rnd.x-.5)/float(count));
    vec3 p=vec3(0.), outward=vec3(0.);
    if (shape==12 || shape==13) {
        p=vec3(0.,0.,(2.*u-1.)*radius.z);
    } else if (shape>=1 && shape<=3) {
        float angle=volume.y+u*volume.x;
        outward=vec3(cos(angle),0.,sin(angle));
        p=outward*radius;
        if (shape==3) p*=sqrt(rnd.z);
    } else if (shape==10 || shape==11) {
        p=(2.*rnd-1.)*radius;
    } else if (shape==14) {
        float side=rnd.y<.5 ? -1. : 1.;
        p=(rnd.x<.5 ? vec3(side,0.,2.*u-1.) : vec3(2.*u-1.,0.,side))*radius;
        outward=p/max(.001,length(p));
    }
    p+=(variation-.5)*launch.z*2.;
    vec3 v=velocity+outward*launch.x;
    float phi=tau*rnd.y;
    v+=vec3(cos(phi),0.,sin(phi))*sin(launch.y*rnd.z)*length(velocity);
    // Closed form of the drag/gravity recurrence, including fractional ticks.
    float drag=volume.z;
    float travel=ticks, fall=.5*ticks*(ticks+1.);
    if (drag<.9999) {
        travel=(1.-pow(drag,ticks))/(1.-drag);
        fall=(ticks-drag*travel)/(1.-drag);
    }
    p+=v*travel+gravity*fall;
    vec2 quad=vec2(gl_VertexID&1,gl_VertexID>>1);
    if (droplets) {
        // Resolve the bright flecks of the impact texture as short ballistic arcs.
        // Share the parent footprint, but keep the drops close to the waterline.
        float reach=min(18.,size.x);
        float h=4.*age*(1.-age);
        vec3 arc=vec3(cos(phi),0.,sin(phi));
        p+=reach*(arc*age*.22+vec3(0.,h*(.06+.20*variation.z),0.));
        vec3 center=(world*vec4(translation+mat3(orient)*p,1.)).xyz;
        float width=reach*(.003+.006*variation.y)*length(world[0].xyz);
        vec2 drop=spin(.65*cos(phi)*(2.*age-1.))*((quad-.5)*vec2(1.,1.+2.*abs(2.*age-1.)));
        worldPoint=center+width*(rightAxis*drop.x+upAxis*drop.y);
        gl_Position=camera*vec4(worldPoint,1.);
        uv=quad;
        particle=vec4(primary,h*(.45+.42*variation.x));
        ramp=age;
        return;
    }
    vec3 center=(world*vec4(translation+mat3(orient)*p,1.)).xyz;
    uv=meshSprite ? aAlbedoUv : vec2(quad.x,1.-quad.y);
    vec2 xy=meshSprite ? aPosition.xy : quad-.5;
    float turn=kind==spray ? (rnd.z-.5)*1.1 : phi+age*(variation.y-.5)*1.6;
    vec2 extent=size.xy*sampleKeys(sizes,scaleCount,vec3(1.),age).xy;
    vec2 plane=spin(turn)*(xy*extent)*(.76+.4*variation.z);
    worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
    float alpha=sampleKeys(opacity,alphaCount,vec3(1.),age).x;
    alpha*=smoothstep(0.,.13,age)*(1.-smoothstep(.66,1.,age));
    if (kind==impact) {
        // Limit accumulated opacity in small pools with dense rings of sprites.
        float span=(shape==2 ? 4.*length(radius.xz) : 2.*length(radius))+size.x;
        float layers=float(count)*size.x/max(.1,span);
        alpha*=min(1.,13./max(1.,layers));
    }
    if (meshSprite) alpha*=aVertexColor.a;
    ramp=age;
    particle=vec4(sampleKeys(colors,colorCount,primary,age),alpha);
    gl_Position=camera*vec4(worldPoint,1.);
}

const int chimney=99;
void depthsVolume(float frame,float index) {
    if (kind==darkMist || kind==paleMist) {
        uv=aAlbedoUv;
        ramp=0.;
        particle=vec4(primary,1.);
        worldPoint=(world*vec4(translation+mat3(orient)*(aPosition.xyz*size),1.)).xyz;
        gl_Position=camera*vec4(worldPoint,1.);
        return;
    }
    float clock=frame/life+(index+.5)/float(count);
    float age=fract(clock);
    vec3 rnd=scatter(11.+index+floor(clock)*float(count)+float(kind));
    vec3 offset=vec3(0.);
    float a=tau*rnd.x;
    vec2 radial=vec2(cos(a),sin(a));
    float angle=a+age*.95;
    if (kind==furnace || kind==furnaceChip || kind==chimney) {
        float ticks=life*age;
        offset=velocity*ticks;
        offset.y+=.00004*ticks*ticks;
        offset.xz+=radial*(.28+age*(.8+2.1*rnd.z))+.08*offset.y;
        if (kind==chimney) offset=mat3(orient)*offset;
    } else {
        offset.xz=radial*sqrt(rnd.y)*radius.xz;
        offset.y=kind==castleHaze ? (rnd.z-.5)*radius.y : (rnd.z-.42)*radius.y+age*2.;
        if (kind==castleHaze) angle=(rnd.z-.5)*.52;
    }
    vec3 center=(world*vec4(translation+offset,1.)).xyz;
    vec2 extent=sampleKeys(sizes,scaleCount,vec3(1.),age).xy*size.xy;
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=spin(angle)*((uv-.5)*extent);
    worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
    spriteSeed=rnd.xy;
    ramp=age;
    float alpha=sampleKeys(opacity,alphaCount,vec3(1.),age).x;
    particle=vec4(sampleKeys(colors,colorCount,primary,age),alpha*smoothstep(0.,.06,age)*(1.-smoothstep(.85,1.,age)));
    gl_Position=camera*vec4(worldPoint,1.);
}

const int bubble=41, burstRing=42, burstSheet=43, burstDrop=44;
uniform vec3 bubbleCenter, bubbleState;
void floatingWater(float index) {
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 corner=uv*2.-1.;
    float r=bubbleState.x;
    vec3 center=bubbleCenter;
    vec2 plane;
    float opacity=1.;
    ramp=clamp(bubbleState.z*30./life,0.,1.);
    if (kind==bubble) {
        // Size a camera-facing disc to contain the sphere's perspective silhouette.
        float dist=distance(center,eye);
        float ratio=min(.91,r/max(dist,.01));
        plane=corner*(1.1*r*inversesqrt(1.-ratio*ratio));
        opacity=smoothstep(.04,.47,bubbleState.y)*smoothstep(.94,1.16,dist/r);
    } else if (kind==burstRing) {
        plane=corner*size.x*(.37+.47*ramp);
        opacity=1.-ramp;
    } else {
        vec3 rand=scatter(index+layerSeed+dot(world[3].xyz,vec3(.034,.17,.38)));
        spriteSeed=rand.xy;
        float phi=tau*(index+rand.y*.65)/float(count)+layerSeed;
        float h=2.*rand.x-1.;
        vec3 dir=vec3(cos(phi),0.,sin(phi))*sqrt(max(0.,1.-h*h))+vec3(0.,h,0.);
        float age=bubbleState.z;
        float travel=age*(.6+rand.z)*3.7;
        center+=dir*(r*.8+travel);
        center.y+=age*(1.1-4.4*age);
        vec2 extent=size.xy*(kind==burstSheet ? .61+.29*ramp : .4+.42*rand.z);
        if (kind==burstDrop) extent.y*=1.+ramp*2.;
        plane=spin(kind==burstDrop ? -.5*dir.x : phi+.72*ramp)*(corner*extent);
        opacity=(1.-smoothstep(.14,1.,ramp))*(.63+.37*rand.z);
    }
    worldPoint=center+rightAxis*plane.x+upAxis*plane.y;
    particle=vec4(primary,opacity);
    gl_Position=camera*vec4(worldPoint,1.);
}

const int windColumn=45, windTrail=46, liftSnow=47, stormWall=48, squall=49, snowfall=50, spindrift=51, windArc=52;

// Keep the weather world-locked while recycling particles outside the view.
// Integrate the gust speed so a change in wind never moves a flake backwards.
void blizzard(float frame, float id) {
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    vec3 rnd=scatter(id+17.31*float(kind));
    spriteSeed=rnd.xy;
    float sec=frame/30.;
    float gust=.5+.5*sin(sec*1.36+.62*sin(.47*sec));
    float age=fract(frame/life+rnd.z);
    ramp=age;
    float a=1.;
    vec3 center=world[3].xyz;
    vec3 tint=vec3(.84,.935,1.);
    vec3 across=rightAxis, vertical=upAxis;
    if (kind==windArc) {
        // BottomCircle: stagger the rings by their emission interval and
        // curl the leading ends upwards as the flow clears the hatch.
        uv=vec2(float(gl_VertexID>>1)/32.,gl_VertexID&1);
        age=fract(frame/life+id/float(count));
        float t=uv.x;
        float angle=tau*(rnd.x+age*.78+t*(.28+.36*rnd.y));
        float r=size.x*length(world[0].xyz)*(.34+.19*rnd.z+.07*t);
        float h=size.y*length(world[1].xyz);
        float y=1.5+translation.y+h*(age*(.72+1.8*rnd.z)+t*(.24+.45*age));
        vec3 radial=vec3(cos(angle),0.,sin(angle));
        center+=radial*r+vec3(0.,y,0.);
        plane=vec2(0.,(uv.y-.5)*h*(.14+.12*rnd.y));
        vertical=vec3(0.,1.,0.)+.42*radial;
        a=sin(age*3.14159)*.68;
    } else if (kind<=liftSnow) {
        // The full bank's wind is in actor units, its snow and the weak
        // bank are in metres. Never scale the full snow velocity by 50.
        float width=length(world[0].xyz), height=length(world[1].xyz);
        float angle=tau*rnd.x+age*1.35;
        if (kind==windColumn) {
            angle=tau*(id/float(count)+sec*.036);
            vec3 radial=vec3(cos(angle),0.,sin(angle));
            float r=size.x*width*(width>2. ? .86 : .45);
            float h=size.y*height;
            center+=radial*r+vec3(0.,h*.5+1.,0.);
            plane*=vec2(r*.91,h);
            across=vec3(-radial.z,0.,radial.x);
            vertical=vec3(0.,1.,0.);
            a=.16+.09*gust;
        } else {
            bool ice=kind==liftSnow;
            float s=ice ? 1. : width;
            float rise=ice ? 1. : height;
            float extent=radius.x*s*sqrt(.14+.86*rnd.y);
            center.xz+=vec2(cos(angle),sin(angle))*extent*(1.+.24*age);
            center.y+=translation.y+velocity.y*rise*age*life*(.84+.22*rnd.x);
            a=sampleKeys(opacity,alphaCount,vec3(1.),age).x*smoothstep(.25,2.,center.y-world[3].y);
            if (ice) {
                plane=spin(angle+sec*2.)*(plane*size.xy*vec2(.32,.72)*(.4+.55*rnd.x));
                tint=sqrt(primary)*1.1;
            } else {
                plane=spin(.13*sin(angle))*(plane*size.xy*vec2(s,rise)*vec2(1.7,1.));
                a*=2.8;
            }
        }
    } else if (kind==stormWall) {
        float angle=tau*(id/float(count)+frame/life*.12);
        center+=vec3(cos(angle)*radius.x*.52,translation.y+90.+(rnd.y-.5)*230.,sin(angle)*radius.z*.52);
        plane=spin((rnd.x-.5)*.5)*(plane*size.xy*(.88+.46*rnd.z));
        tint=mix(vec3(.37,.49,.64),sqrt(primary),rnd.y);
        a=.78;
    } else {
        vec3 dir=normalize(world[0].xyz);
        vec3 side=normalize(world[2].xyz);
        vec3 flow=normalize(dir+.46*side);
        if (kind==spindrift) {
            vec4 bank=sources[gl_InstanceID/count];
            age=fract(frame/life*2.+bank.w+float(gl_InstanceID%count)/float(count));
            center=bank.xyz+flow*(age*14.-2.)+side*(rnd.x-.5)*5.;
            center.y+=.35+age*(.8+2.1*rnd.y);
            vec2 axis=vec2(dot(flow,rightAxis),dot(flow,upAxis));
            plane=spin(atan(axis.y,axis.x+.0001))*(plane*vec2(6.+8.*length(axis),3.4)*(.64+age));
            a=sin(age*3.14159)*(.28+.38*gust)*(1.-smoothstep(97.,175.,distance(center,eye)));
        } else {
            bool flake=kind==snowfall;
            float span=flake ? 54. : 114.;
            float drift=sec*10.-2.8*cos(1.36*sec)-1.3*cos(.47*sec);
            vec3 p=center+rnd*span+flow*(drift*(.72+.53*rnd.z))+side*sin(sec*1.5+rnd.x*36.);
            p.y-=sec*(flake ? 2.7+rnd.x*1.3 : .5);
            vec3 delta=mod(p-eye+span*.5,span)-span*.5;
            center=eye+delta;
            a=1.-smoothstep(.32,.495,length(delta)/span);
            // Suppress the volume under the deck, not over open sky alongside it.
            vec3 v=center-world[3].xyz;
            vec2 deck=abs(vec2(dot(dir,v),dot(side,v)));
            float hull=(1.-smoothstep(56.,67.,deck.x))*(1.-smoothstep(135.,153.,deck.y));
            a*=1.-hull*(1.-smoothstep(37.,40.,v.y))*smoothstep(-35.,-20.,v.y);
            if (flake) {
                vec3 speed=flow*(7.+7.*gust)-vec3(0.,3.4,0.);
                vec2 projected=vec2(dot(speed,rightAxis),dot(speed,upAxis));
                float w=.045+.112*rnd.y;
                plane=spin(atan(projected.y,projected.x+.0001))*(plane*vec2(w+.018*length(projected),w));
                a*=.63+.28*gust;
                tint=sqrt(primary)*1.12;
            } else {
                plane=spin(.12*sin(sec+rnd.y*5.))*(plane*size.xy*vec2(2.25,.57));
                a*=.29+.48*gust;
            }
        }
    }
    worldPoint=center+across*plane.x+vertical*plane.y;
    particle=vec4(tint,a);
    gl_Position=a<.001 ? vec4(2.,2.,2.,1.) : camera*vec4(worldPoint,1.);
}

const int sandHaze=53, sandGrain=54, airDust=55, sandLift=56, ventGrain=57, beamDust=58, beamGlow=59, mirrorAura=60;

void pyramid(float frame, float id) {
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    int source=gl_InstanceID/count;
    float sec=frame/30.;
    vec3 center=world[3].xyz;
    vec3 tint=sqrt(max(primary,vec3(0.)));
    vec3 rnd=scatter(id+float(kind)*3.71);
    float a=1.;
    ramp=0.;
    if (kind>=beamDust) {
        vec4 origin=sources[2*source], axis=sources[2*source+1];
        float len=length(axis.xyz);
        vec3 dir=axis.xyz/len;
        float r=origin.w;
        center=origin.xyz;
        if (kind==beamDust) {
            vec3 tangent=normalize(cross(dir,abs(dir.y)<.85 ? vec3(0.,1.,0.) : vec3(1.,0.,0.)));
            vec3 crossAxis=cross(tangent,dir);
            float angle=tau*rnd.x+sec*(.23+.24*rnd.y);
            float along=fract(rnd.z+sec*(.11+.16*rnd.y)/len);
            float offset=sqrt(rnd.y)*(.91+.28*sin(angle*2.+sec*.63));
            center+=axis.xyz*along+r*offset*(tangent*cos(angle)+crossAxis*sin(angle));
            float flicker=.68+.32*cos(sec*(1.7+rnd.z)+rnd.x*25.);
            float diameter=size.x*(2.2+4.5*rnd.x)*flicker;
            plane*=diameter;
            float density=clamp(len*r*.16,.14,1.);
            a=step(fract(id*.618),density)*flicker*(1.-smoothstep(.79,1.16,offset))*
                smoothstep(0.,.08,min(along,1.-along));
            tint=vec3(1.,.86,.52);
        } else {
            bool bounce=axis.w>.5;
            if (bounce!=(kind==mirrorAura)) a=0.;
            center+=dir*min(len*.12,r*.18);
            float facing=abs(dot(dir,normalize(eye-center)));
            plane*=size.x*(bounce ? 2.65 : r)*(.85+.25*facing);
            a*=.48+.28*facing;
            tint=mix(vec3(1.,.84,.44),tint,bounce ? .56 : .23);
        }
    } else if (kind==airDust) {
        // Recycle only beyond the fade. Camera travel must not drag dust.
        vec3 p=rnd*28.+vec3(.26,-.09,.08)*sec;
        p+=.27*sin(sec*vec3(.73,.61,.52)+rnd.zxy*24.);
        vec3 delta=mod(p-eye,28.)-14.;
        center=eye+delta;
        vec3 room=center-world[3].xyz;
        float wall=abs(room.x)+abs(room.z)+.87*max(room.y+124.,0.);
        a=(1.-smoothstep(9.,14.,length(delta)))*(1.-smoothstep(176.,204.,wall))*
            smoothstep(-178.,-159.,room.y)*(.42+.28*sin(sec*1.2+rnd.z*60.));
        plane*=.021+.047*rnd.y;
    } else if (kind==ventGrain) {
        float age=fract(frame/life+rnd.y);
        float angle=tau*rnd.z+age*3.7;
        vec3 local=vec3(cos(angle),0.,sin(angle))*(.08+.39*rnd.x);
        local.y=age*(1.6+.7*rnd.x);
        center=(world*vec4(local,1.)).xyz;
        plane=spin(.42*sin(angle))*(plane*vec2(.032,.084));
        a=sin(3.14159*age);
    } else if (kind==sandLift) {
        float age=fract(frame/life+rnd.y);
        float angle=tau*rnd.z+age*2.5;
        vec3 local=translation+velocity*life*age;
        local.xz+=vec2(cos(angle),sin(angle))*radius.x*(.36+.64*rnd.x);
        center=(world*vec4(local,1.)).xyz;
        plane=spin(.31*sin(angle))*(plane*size.xy*vec2(1.5,4.8));
        a=.38*sin(3.14159*age);
        tint=vec3(.97,.81,.53);
        ramp=age;
    } else {
        vec4 bank=sources[source];
        bool pile=bank.w>=1.;
        float index=float(gl_InstanceID%count);
        float seed=bank.w*100.;
        float phase=frame/(life*(kind==sandHaze ? 4.2 : 1.65))+bank.w+index/float(count);
        float age=fract(phase);
        rnd=scatter(seed+index+floor(phase)*float(count));
        vec2 drift=vec2(.81,-.59);
        center=bank.xyz;
        center.xz+=(rnd.xy-.5)*radius.x*(pile ? .52 : 1.5);
        center.xz+=drift*(age-.35)*length(velocity)*life*(.48+.38*rnd.z)*(pile ? .54 : 1.);
        float d=distance(center,eye);
        a=sin(age*3.14159)*(.74+.26*sin(seed+sec*1.35));
        if (kind==sandHaze) {
            center.y+=.32+age*(.36+1.1*rnd.z);
            vec2 axis=vec2(dot(rightAxis.xz,drift),dot(upAxis.xz,drift));
            plane=spin(atan(axis.y,axis.x+.0001))*(plane*size.xy*vec2(.35+.48*length(axis),.22)*(.65+.51*age));
            a*=(1.-smoothstep(52.,80.,d))*(pile ? .84 : 1.);
        } else {
            center.y+=.06+sin(age*3.14159)*(.13+.52*rnd.y);
            plane=spin(age*2.+rnd.z*6.)*(plane*size.xy*.032);
            a*=1.-smoothstep(16.,36.,d);
        }
        ramp=age;
    }
    spriteSeed=rnd.xy;
    worldPoint=center+rightAxis*plane.x+upAxis*plane.y;
    particle=vec4(tint,a);
    gl_Position=a<.001 ? vec4(2.,2.,2.,1.) : camera*vec4(worldPoint,1.);
}

const int barrierScreen=61, wireSpark=62, lampCone=63, lampDust=64, spiritGlow=65, spiritRing=66,
    spiritWave=67, spiritDust=68, constructDust=69, eyeGlow=70, eyeHalo=71, socketTrace=72;

void spirit(float frame,float id) {
    int i=gl_InstanceID;
    uv=vec2(gl_VertexID&1,(gl_VertexID>>1)&1);
    vec3 rnd=scatter(id+float(kind)*2.7+dot(world[3].xyz,vec3(.021,.033,.012)));
    spriteSeed=rnd.xy;
    float t=frame/30.;
    float age=fract(frame/life+rnd.x);
    ramp=age;
    vec3 p=translation;
    vec2 plane=(uv-.5)*size.xy;
    vec3 tint=primary;
    float a=1.;
    if (kind==barrierScreen || kind==socketTrace) {
        float u=float(gl_VertexID>>1)/(kind==barrierScreen ? 64. : 32.);
        uv=vec2(u,gl_VertexID&1);
        vec2 dir=vec2(cos(tau*u),sin(tau*u));
        plane=vec2(0.);
        if (kind==barrierScreen) {
            p.xz+=radius.x*dir;
            p.y+=(uv.y-.5)*size.y;
        } else {
            vec4 socket=sources[2*i], extra=sources[2*i+1];
            spriteSeed=extra.yx;
            p=socket.xyz;
            p.xy+=dir*(vec2(socket.w,extra.x)*.91+(uv.y-.5)*size.x);
            tint=primary/max(primary.g,1.);
        }
    } else if (kind==wireSpark || kind==constructDust) {
        vec4 anchor=sources[i];
        p=anchor.xyz;
        if (kind==wireSpark) {
            float interval=mix(95.,228.,rnd.z);
            age=fract(frame/interval+anchor.w+rnd.x)*interval/life;
            a=age>=1. ? 0. : 1.-age;
            plane=spin(tau*rnd.y)*plane*(.32+.35*min(age,1.));
            tint+=vec3(.25,.22,.06);
        } else {
            age=fract(frame/life+anchor.w);
            p.y+=age*(.32+.62*rnd.y);
            p.xz+=.18*vec2(cos(t*1.45+tau*rnd.z),sin(t*1.45+tau*rnd.z));
            plane=spin(tau*rnd.y+t*.45)*plane*(.8+rnd.z);
            a=sin(age*3.14159);
            tint+=vec3(.14,0.,.4);
        }
    } else if (kind==lampCone) {
        // Local +Y points away from the pedestal, including ceiling mounts.
        p.y+=uv.y*size.y;
        plane.y=0.;
        tint=vec3(.63,1.,.77);
    } else if (kind==lampDust) {
        p.y+=age*size.y*76.;
        p.xz+=age*vec2(sin(t*.6+tau*rnd.y),cos(t*.65+tau*rnd.z));
        a=sin(age*3.14159);
    } else if (kind==spiritDust) {
        float angle=rnd.y*tau+age*3.;
        p+=vec3(cos(angle)*(.42+rnd.z*.6),age*2.4-1.,sin(angle)*.58);
        plane=spin(angle)*plane;
        tint=normalize(primary)+vec3(.29,.15,.22);
        a=sin(age*3.14159);
    } else if (kind==spiritWave) {
        float angle=id*tau/float(count)+t*.56;
        vec2 radial=vec2(cos(angle),sin(angle));
        plane=spin(angle)*plane*vec2(.95,1.4)+radial*(.55+.09*sin(angle*3.+t));
        a=.46+.24*sin(t*1.7+id);
    } else if (kind==spiritRing) {
        plane=spin(-t*.21)*plane;
    } else if (kind==spiritGlow) {
        tint=vec3(.56,.38,1.);
        plane*=1.65;
    } else {
        a=.78+.16*cos(t*2.15);
        if (kind==eyeHalo) plane*=.77+.06*sin(t*2.15);
        else plane*=1.7;
    }
    worldPoint=(world*vec4(p,1.)).xyz+length(world[0].xyz)*(rightAxis*plane.x+upAxis*plane.y);
    particle=vec4(tint,a);
    gl_Position=a<.001 ? vec4(2.,2.,2.,1.) : camera*vec4(worldPoint,1.);
}

const int supercell=73, cloudFlash=74, sheetBolt=75, strike=76, charge=77, strikeSpike=78,
    strikeSpark=79, strikeSteam=80, rainMist=81, rainFar=82, rainNear=83;
uniform float strikeFlash;
uniform vec3 stormCenter, strikePoint;

// All four forks share an exact vertex with the main discharge.
vec3 channel(float stepId,float seed) {
    float u=stepId/64.;
    vec2 slow=mix(scatter(floor(stepId/8.)+seed).xy,scatter(floor(stepId/8.)+seed+1.).xy,fract(stepId/8.));
    vec2 jag=(slow-.5)*19.+(scatter(stepId+seed*9.).xy-.5)*4.3;
    jag*=min(1.,u*10.);
    return vec3(jag.x,u*156.,jag.y);
}

vec3 branchPoint(float fork,float j,float seed) {
    if (fork==0.) return channel(j,seed);
    vec3 start=channel(7.+fork*7.,seed);
    vec3 delta=vec3(cos(fork*2.4+seed)*34.,-min(start.y-1.,20.+fork*5.),sin(fork*2.4+seed)*34.);
    // Smaller, correlated kinks along the forks avoid a sawtooth silhouette.
    float k=j*.25;
    vec3 bend=mix(scatter(seed+fork*81.+floor(k)),scatter(seed+fork*81.+floor(k)+1.),fract(k));
    return start+delta*(j/64.)+(bend-.5)*min(j,3.4)+(scatter(seed+j)-.5)*min(j,.7);
}

void tempest(float frame,float id) {
    float t=frame/30.;
    float cycle=floor(t/8.);
    float age=mod(t,8.)-1.;
    vec3 rnd=scatter(id+layerSeed+3.2);
    uv=vec2(gl_VertexID&1,(gl_VertexID>>1)&1);
    vec2 q=uv-.5;
    vec2 plane=q*size.xy;
    vec3 center=stormCenter+translation;
    float a=1.;
    spriteSeed=rnd.xy;
    ramp=age;
    if (kind>=rainMist) {
        // Wrap a world-space lattice about the camera. Moving the camera
        // changes the visible cells, not each drop's velocity or orientation.
        bool farDrop=kind==rainFar;
        float extent=farDrop ? min(radius.x,48.) : radius.x;
        vec3 span=vec3(2.*extent,life*abs(velocity.y),2.*extent);
        vec3 fall=velocity+abs(velocity.y)*vec3(.145+.032*sin(t*.65),0.,-.067);
        vec3 path=velocity*frame+abs(velocity.y)*vec3(.145*frame-1.48*cos(t*.65),0.,-.067*frame);
        vec3 offset=(fract(rnd+(path+translation-eye)/span)-.5)*span;
        center=eye+offset;
        float range=length(offset);
        a=(1.-smoothstep(.72,1.,range/extent))*smoothstep(farDrop ? 8. : .95,farDrop ? 16. : 2.4,range);
        a*=1.-smoothstep(.4,.5,abs(offset.y)/span.y);
        if (kind==rainMist) {
            plane*=vec2(2.1,1.35);
            a*=.105;
        } else {
            vec2 direction=vec2(dot(rightAxis,fall),dot(upAxis,fall));
            float speed=length(direction);
            vec2 along=direction/max(speed,.001);
            plane=along*q.y*speed*.72+vec2(along.y,-along.x)*q.x*size.x;
            a*=(farDrop ? .34 : .58)*(.66+.34*rnd.x);
        }
    } else if (kind==supercell) {
        float theta=tau*(id/3.+layerSeed*.1)+.018*t;
        center+=vec3(cos(theta)*.8,.25*(rnd.z-.25),sin(theta)*.64)*size;
        plane*=vec2(1.7,.87);
        a=.62*smoothstep(.24,.84,length(center-eye)/size.x);
    } else if (kind==cloudFlash || kind==sheetBolt) {
        // Distant sheet lightning also occurs on islands without a conductor.
        float beat=floor(t/5.7);
        vec3 seed=scatter(beat+27.);
        float elapsed=mod(t,5.7)-2.6;
        center=stormCenter+(seed-.5)*vec3(455.,92.,395.);
        spriteSeed=seed.xy;
        ramp=elapsed;
        a=elapsed<0. ? 0. : exp(-elapsed*(kind==cloudFlash ? 4.5 : 10.));
        a*=smoothstep(18.,90.,length(center-eye));
        if (kind==cloudFlash) plane*=1.85;
        else plane.y-=size.y*.21;
    } else if (kind==strike) {
        float j=mod(id,64.), fork=floor(id/64.), seed=cycle*29.+16.;
        vec3 start=strikePoint+branchPoint(fork,j,seed);
        vec3 end=strikePoint+branchPoint(fork,j+1.,seed);
        vec3 direction=end-start;
        vec3 normal=cross(direction,(start+end)*.5-eye);
        float width=(1.55+.008*length(eye-start))*(fork==0. ? 1. : .44);
        vec3 side=normal/max(.0001,length(normal));
        center=mix(start,end,uv.y)+side*(q.x*2.*width);
        // Rounded tips cover the join even when a segment is nearly edge on.
        vec3 forward=cross(side,normalize((start+end)*.5-eye));
        center-=forward*(q.y*2.*width);
        spriteSeed.x=abs(dot(direction,forward))/width;
        plane=vec2(0.);
        a=strikeFlash*(fork==0. ? 1.-smoothstep(.62,1.,j/64.) : .72*(1.-smoothstep(.16,1.,j/64.)));
    } else if (kind==charge) {
        center=strikePoint+vec3(rnd.x-.5,.9+rnd.y,rnd.z-.5)*2.;
        a=smoothstep(-.75,-.08,age)*(.62+.38*sin(t*24.+id*2.));
        plane=spin((rnd.y-.5)*2.)*plane;
    } else {
        center=strikePoint+translation;
        float angle=tau*rnd.z;
        if (kind==strikeSpike) {
            plane=spin((rnd.x-.5)*2.7)*vec2(plane.x,(1.-uv.y)*size.y*(.46+rnd.y));
            a=.62*(1.-smoothstep(0.,life/30.,age));
        } else if (kind==strikeSpark) {
            vec3 v=vec3(cos(angle)*(3.+rnd.x*8.),4.+rnd.y*10.,sin(angle)*(3.+rnd.x*8.));
            center+=v*age;
            center.y-=11.*age*age;
            a=(1.-smoothstep(.23,1.35,age))*smoothstep(-.25,0.,center.y-strikePoint.y);
            plane=spin(angle+age*3.)*plane*vec2(.55,1.7);
        } else {
            center.xz+=vec2(cos(angle),sin(angle))*(.75+age*2.5);
            center.y+=age*(1.6+rnd.x);
            a=.3*smoothstep(.02,.28,age)*(1.-smoothstep(.44,2.45,age));
            plane*=.52+.6*age;
        }
    }
    worldPoint=center+rightAxis*plane.x+upAxis*plane.y;
    particle=vec4(primary,a);
    gl_Position=a<.001 ? vec4(2.,2.,2.,1.) : camera*vec4(worldPoint,1.);
}

const int crystalGlow=88, crystalDust=89, crystalAura=90, guideBeam=91;
void crystal(float frame,float id) {
    float t=frame/30.;
    vec3 rnd=scatter(id+11.);
    float age=fract(frame/life+rnd.x);
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec3 center=world[3].xyz;
    vec2 plane=(uv-.5)*size.xy;
    spriteSeed=rnd.xy;
    ramp=age;
    float a=1.;
    if (kind==guideBeam) {
        vec3 axis=normalize(translation-center);
        vec3 side=cross(axis,eye-center);
        side/=max(length(side),.00001);
        float along=uv.y;
        // Scroll from the shrine's seal to the crystal in world metres.
        uv.y*=distance(translation,center);
        center=mix(center,translation,along)+side*plane.x;
        plane=vec2(0.);
    } else if (kind==crystalDust) {
        float phi=rnd.y*tau+age*2.7;
        float r=.38+.56*rnd.z;
        center+=(world*vec4(r*cos(phi),age*2.58-1.2,r*sin(phi),0.)).xyz;
        plane=spin(phi)*plane*(3.+rnd.x*3.);
        a=sin(age*3.14159);
    } else if (kind==crystalAura) {
        float angle=id*3.14159+t*.63;
        plane=spin(angle)*plane*vec2(.64,.94);
        a=.43+.12*sin(angle*2.);
    } else {
        plane*=1.1;
        a=.76+.1*sin(t*2.);
    }
    worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
    particle=vec4(primary,a);
    gl_Position=camera*vec4(worldPoint,1.);
}

const int portal=92, portalMotes=93, screenBeam=94, bandVeil=95, bandLine=96, sunShaft=97, forestMist=98;
void sanctuary(float frame, float index) {
    if (kind==portalMotes) {
        float cycle=frame/life+(index+.5)/float(count);
        float t=fract(cycle);
        vec3 rnd=scatter(index+17.+floor(cycle)*float(count));
        float a=tau*rnd.x+t*.75;
        vec3 local=vec3(cos(a)*radius.x*sqrt(rnd.z),radius.y*t,.28*sin(a));
        local+=velocity*t*life;
        worldPoint=(world*vec4(translation+mat3(orient)*local,1.)).xyz;
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        vec2 plane=spin(a)*(uv-.5)*size.xy*length(world[0].xyz);
        worldPoint+=rightAxis*plane.x+upAxis*plane.y;
        particle=vec4(sampleKeys(colors,colorCount,primary,t),sin(t*3.141593));
        ramp=t;
    } else {
        vec3 p=aPosition.xyz*size;
        if (kind==screenBeam) p.z=-p.z;
        worldPoint=(world*vec4(translation+mat3(orient)*p,1.)).xyz;
        uv=aAlbedoUv;
        particle=vec4(primary,aVertexColor.a);
        ramp=aVertexColor.g;
        spriteSeed=vec2(aPosition.y,translation.x);
    }
    gl_Position=camera*vec4(worldPoint,1.);
}

const int chasmBed=100, chasmRibbon=101, chasmSmoke=102, chasmSpark=103, gloomCoil=104, gloomHaze=105, groundSpark=106;
const int sandRoof=107, sandWall=108, sandGust=109, airborneSand=110, snowSquall=111, snowDistant=112, snowLocal=113;
const int hearthFlame=114, hearthGlow=115, hearthEmber=116, hearthSmoke=117, signalSmoke=118;
const int springMist=119, springPlume=120, springDistant=121, caveSteam=122, springBubble=123, tableSteam=124;

void hearth(float frame) {
    vec4 src=sources[gl_InstanceID/count];
    float id=float(gl_InstanceID%count);
    float seed=dot(src.xyz,vec3(.217,.567,.163));
    vec3 rnd=scatter(seed+id*1.73);
    float sec=frame/30.;
    float age=fract(frame/life+rnd.x);
    float flicker=.52*sin(sec*8.1+seed)+.31*sin(13.6*sec+seed*3.)+.17*sin(sec*23.+seed);
    float d=distance(src.xyz,eye);
    float limit=clamp(125.*size.y*src.w,55.,360.);
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    vec3 p=vec3(0.);
    float a=1.-smoothstep(limit*.74,limit,d);
    ramp=age;
    spriteSeed=rnd.xy;
    if (kind==hearthFlame) {
        float angle=tau*id/3.+seed+sec*.49;
        float h=id==0. ? 1. : .38+.39*rnd.z;
        if (id>0.) p.xz=vec2(cos(angle),sin(angle))*size.x*.23;
        plane.y+=.5;
        plane*=size.xy*vec2(id==0. ? .91 : .48,h*(1.+.09*flicker+.09*sin(sec*10.+angle)));
        plane.x+=uv.y*size.x*(.08*sin(sec*4.2+angle)+.044);
        ramp=id==0. ? 1. : .68;
    } else if (kind==hearthGlow) {
        plane*=size.y*1.94;
        p.y=.33*size.y;
        a*=.83+.13*flicker;
    } else if (kind==hearthEmber) {
        float angle=tau*rnd.y+age*3.;
        p.xz=vec2(cos(angle),sin(angle))*size.x*(.14+.37*rnd.z*age);
        p.y=size.y*(.25+age*(.65+1.52*rnd.z));
        p.x+=.22*size.y*age*age;
        plane*=vec2(.02,.052)*clamp(size.y,.6,2.5)*(.55+rnd.y);
        plane=spin(.46*sin(age*7.+angle))*plane;
        a*=sin(age*3.14159)*(1.-smoothstep(45.,65.,d));
    } else {
        bool signal=kind==signalSmoke;
        p=translation+velocity*age*life;
        p.y+=signal ? .86 : .26;
        p.xz+=vec2(sin(age*5.+seed+sec*.55),cos(age*3.+rnd.z*3.))*size.x*age*.61;
        p.x+=age*age*size.x;
        plane=spin(rnd.y*tau+age*.58)*plane*size.xy*(.61+age*1.24);
        a=sin(age*3.14159)*(1.-smoothstep(signal ? 320. : 70.,signal ? 480. : 105.,d));
    }
    worldPoint=src.xyz+(p+rightAxis*plane.x+upAxis*plane.y)*src.w;
    particle=vec4(primary,a*smoothstep(.05,.37,d));
    gl_Position=camera*vec4(worldPoint,1.);
}

void thermalPool(float frame,float id) {
    float seed=dot(world[3].xyz+translation,vec3(.13,.31,.27));
    vec3 rnd=scatter(seed+id+float(kind));
    float age=fract(frame/life+rnd.x);
    float angle=rnd.y*tau;
    vec3 p=translation;
    p.xz+=vec2(cos(angle),sin(angle))*sqrt(rnd.z)*radius.xz;
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec2 plane=uv-.5;
    float a=sin(age*3.14159);
    if (kind==springBubble) {
        p.y+=.08+age*age*size.y*.38;
        plane*=size.x*(.11+.19*rnd.z)*vec2(1.,1.18);
    } else {
        bool low=kind==springMist || kind==caveSteam;
        float extent=low ? .32 : kind==tableSteam ? .59 : .22;
        p.y+=size.y*extent*(.15+age)*.83+velocity.y*life*age;
        p.xz+=vec2(.52+sin(seed+age*3.+frame*.013),cos(angle+age*3.))*age*size.x*.14;
        plane=spin(.19*sin(angle+age*2.))*plane*size.xy*(.66+age*.56);
        plane.y*=extent;
        plane.x*=low ? .95 : .42;
    }
    spriteSeed=rnd.yz;
    ramp=age;
    vec3 center=(world*vec4(p,1.)).xyz;
    worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
    particle=vec4(primary,a*smoothstep(.2,max(.5,size.x*.4),distance(center,eye)));
    gl_Position=camera*vec4(worldPoint,1.);
}

void surfaceGloom(float frame,float id) {
    uv=vec2(gl_VertexID&1,gl_VertexID>>1);
    vec3 origin=world[3].xyz;
    float seed=dot(origin,vec3(.052,.019,.033));
    vec3 rnd=scatter(id+12.7+seed);
    float t=frame/30.;
    float age=fract(frame/life+rnd.x);
    float angle=tau*(rnd.z+id/float(count));
    float alpha=1.;
    float scale=length(world[0].xyz);
    vec3 p=translation;
    spriteSeed=rnd.xy;
    if (kind==chasmSpark || kind==groundSpark || kind==gloomHaze) {
        vec2 axis=vec2(cos(angle),sin(angle));
        vec2 plane=uv-.5;
        if (kind==groundSpark) {
            vec4 source=sources[gl_InstanceID/count];
            worldPoint=source.xyz+vec3(axis.x,0.,axis.y)*(source.w*sqrt(rnd.y));
            worldPoint.y+=source.w*(.1+.92*age);
            plane*=size.xy*(.48+.65*rnd.x);
            alpha=1.-smoothstep(65.,114.,distance(eye,worldPoint));
        } else {
            p.xz+=axis*radius.xz*sqrt(rnd.y);
            p.y+=radius.y*(rnd.z-.5);
            p+=velocity*age*life;
            worldPoint=(world*vec4(p,1.)).xyz;
            plane*=size.xy*scale*(.32+.51*rnd.z);
            if (kind==chasmSpark) plane*=1.45;
            if (kind==gloomHaze) {
                worldPoint.y+=age*size.y*.54;
                plane*=1.68;
            }
        }
        worldPoint.xz+=vec2(sin(t*.91+angle),cos(t*.74+angle))*(.24+age);
        plane=spin(angle+t*.53)*plane;
        worldPoint+=rightAxis*plane.x+upAxis*plane.y;
        alpha*=sin(age*3.14159)*smoothstep(.1,1.7,distance(eye,worldPoint));
        ramp=age;
    } else {
        uv=aAlbedoUv;
        vec3 local=aPosition.xyz*size;
        ramp=aVertexColor.g;
        alpha=aVertexColor.a;
        if (kind==chasmRibbon || kind==chasmSmoke) {
            float phase=age*tau;
            float yaw=tau*id/float(count)+seed+t*.29;
            vec2 axis=vec2(cos(yaw),sin(yaw));
            p.xz+=axis*radius.xz*(.61+.26*sin(phase));
            local.xz=spin(-yaw+1.5708)*local.xz;
            float height=clamp(aPosition.y*2.,0.,1.);
            local.xz+=axis*(height*size.x*.17*sin(phase+height*4.));
            if (kind==chasmRibbon) {
                local.y+=velocity.y*age*life;
                alpha*=sin(age*3.14159);
            }
            ramp=height;
        } else if (kind==gloomCoil) {
            local.xz=spin(.033*sin(t*.65+local.y*.017))*local.xz;
        } else {
            // The underside mesh is authored between 0.095 and 0.25 in Y.
            // Seat its flared lip at the locator instead of floating a disc.
            local.y+=size.y*(.012*sin(t+local.x*.17)-.21);
            ramp=length(aPosition.xz);
        }
        worldPoint=(world*vec4(p+mat3(orient)*local,1.)).xyz;
    }
    particle=vec4(primary,alpha);
    gl_Position=camera*vec4(worldPoint,1.);
}

void regionalWeather(float frame,float id) {
    float sec=frame/30.;
    vec3 rnd=scatter(7.4+id+float(kind)*1.93);
    spriteSeed=rnd.xy;
    vec3 center=world[3].xyz;
    float gust=.58+.28*sin(sec*.97)+.14*sin(sec*2.36);
    float a=1.;
    if (kind==sandRoof || kind==sandWall) {
        uv=aAlbedoUv;
        vec3 p=translation;
        vec3 local=aPosition.xyz*size;
        if (kind==sandWall) {
            float angle=tau*id/float(count)+sec*.023;
            vec2 axis=vec2(cos(angle),sin(angle));
            p.xz+=radius.xz*axis;
            p.y+=size.y*(.36*rnd.z+.09*sin(sec+angle*3.));
            local*=vec3(2.3,1.65,1.25);
            local.xz=spin(1.5708-angle)*local.xz;
        } else {
            local.y+=28.*sin(local.x*.008+sec*.22)*cos(local.z*.011+sec*.27);
        }
        worldPoint=(world*vec4(p+mat3(orient)*local,1.)).xyz;
        a=aVertexColor.a;
        ramp=aVertexColor.g;
    } else {
        bool snow=kind>=snowSquall;
        bool cloud=kind==snowSquall || kind==sandGust;
        float span=cloud ? (snow ? 94. : 108.) : kind==snowDistant ? 76. : snow ? 26. : 32.;
        vec3 wind=snow ? vec3(.95,0.,-.31) : vec3(-.89,0.,.46);
        float speed=snow ? 4.5 : 12.;
        float drift=speed*(sec-.27*cos(.97*sec)-.059*cos(2.36*sec));
        // Translate a fixed world lattice, not a set of sprites attached to the eye.
        vec3 p=rnd*span+wind*drift*(.7+.53*rnd.y);
        p.y+=.61*sin(sec*1.41+rnd.x*33.);
        if (snow && !cloud) p.y-=sec*(1.8+2.4*rnd.x);
        vec3 delta=mod(p-eye+span*.5,span)-span*.5;
        float d=length(delta);
        a=(1.-smoothstep(.31,.495,d/span))*smoothstep(.55,cloud ? 13. : 2.4,d);
        if (kind==snowDistant) a*=smoothstep(9.,18.,d);
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        vec2 plane=uv-.5;
        if (cloud) {
            plane=spin(.16*sin(sec*.42+rnd.y*12.))*(plane*size.xy*vec2(3.6,1.48));
            a*=.47+.44*gust;
        } else {
            float width=size.x*(.23+.42*rnd.y)*(snow ? 1.25 : 1.);
            vec3 v=wind*speed*(.62+gust)-vec3(0.,snow ? 3. : .14,0.);
            vec2 screen=vec2(dot(v,rightAxis),dot(v,upAxis));
            plane=spin(atan(screen.y,screen.x+.0001))*(plane*vec2(width+.011*length(screen),width));
        }
        worldPoint=eye+delta+rightAxis*plane.x+upAxis*plane.y;
        ramp=gust;
    }
    particle=vec4(primary,a);
    gl_Position=camera*vec4(worldPoint,1.);
}

const int tearPool=128, tearMotes=129, goalLights=130, goalSwirl=131, blockRing=132, blockRay=133,
    puzzleGlow=134, leaves=135, twinkle=136, startTrail=137, lampLens=138, lampBeam=139,
    fanWind=140, wingTip=141, rocketFlame=142, rocketGlow=143, rocketChip=144,
    shockGlow=145, shockArc=146, hoverRing=147, hoverWind=148, stakeGlow=149;
void puzzle(float frame,float id) {
    bool strip=kind==fanWind || kind==wingTip || kind==shockArc;
    uv=vec2(gl_VertexID&1,float(gl_VertexID>>1)/(strip ? 32. : 1.));
    vec2 q=uv*2.-1.;
    vec3 seed=scatter(3.2+id+dot(world[3].xyz,vec3(.213,.518,.116)));
    float t=frame/30., age=fract(frame/max(life,18.)+seed.y);
    float a=tau*(id/float(count)+t*.08);
    vec3 p=translation;
    vec2 sprite=vec2(0.);
    ramp=age;
    particle=vec4(1.,.75,.22,1.);
    if (kind==tearPool) {
        p.xz+=q*.5*size.x;
    } else if (kind==tearMotes) {
        p+=vec3(cos(a),0.,sin(a))*sqrt(seed.x)*radius.x*.93;
        p.y+=.03+age*(.28+seed.z*.85);
        sprite=q*size.x*(.46+.39*seed.z);
        particle=vec4(primary/max(1.,primary.r),sin(age*tau*.5));
    } else if (kind==goalLights || kind==goalSwirl) {
        if (kind==goalLights) {
            p.xy+=vec2(cos(a),sin(a))*1.74;
            sprite=q*.46;
            particle=vec4(primary,.75+.24*sin(a*3.+t));
        } else p.xy+=spin(-.7*t)*q*2.18;
    } else if (kind==leaves || kind==twinkle) {
        if (translation.y==0.) {
            p.xy+=vec2(cos(a+t),sin(a+t))*(1.74+.26*sin(age*tau));
            p.z+=.24*cos(a*3.);
        } else if (translation.y>1.) {
            p+=vec3(cos(a+t)*.94,.06+age*.7,sin(a+t)*.94);
        } else p+=vec3(cos(a+t)*.42,age*.83-.22,sin(a+t)*.42);
        sprite=spin(a+age*tau)*q*(kind==leaves ? vec2(.092,.15) : vec2(.125));
        particle=vec4(mix(vec3(.54,1.,.12),vec3(1.,.85,.22),seed.z),sin(age*tau*.5));
    } else if (kind==startTrail) {
        p+=vec3(cos(a)*.6,age*.89,sin(a)*.6);
        sprite=q*vec2(.02,.105);
        particle.a=sin(age*tau*.5);
    } else if (kind==blockRing || kind==hoverRing || kind==hoverWind) {
        bool hover=kind!=blockRing;
        ramp=fract(t*.46+id/float(count));
        p.y+=hover ? -.35-ramp*.92 : .045+ramp*.62;
        p.xz+=spin(t+id)*q*(hover ? 1.4+ramp*.88 : 1.1+ramp*.27);
        particle=vec4(hover ? vec3(.25,1.,.73) : vec3(1.,.79,.23),sin(ramp*tau*.5));
    } else if (strip) {
        float u=uv.y;
        float width=.058;
        if (kind==shockArc) {
            vec3 jitter=scatter(89.*id+floor(t*11.)*41.+floor(u*32.));
            float angle=tau*(id/3.+.16*u+floor(t*11.)*.07);
            p+=vec3(cos(angle),sin(angle),.24)*(.13+.61*u)+(jitter-.5)*.20;
            p.z+=.84*u;
            width=.027;
            particle=vec4(1.,.94,.34,.94);
        } else {
            float phase=fract(t*.68+id/float(count));
            float h=(phase*.68+u*.32);
            if (kind==fanWind) {
                float theta=a+3.9*h+t*2.;
                p+=vec3(cos(theta)*(.68+.34*h),sin(theta)*(.68+.34*h),-h*6.7);
            } else {
                float side=mod(id,2.)*2.-1.;
                p+=vec3(side*(4.24+.4*h),.85+.19*sin(h*7.+t),-1.09-h*8.);
            }
            particle=vec4(.72,.96,1.,.52*sin(phase*tau*.5));
        }
        sprite=q.x*width*vec2(cos(a+u*4.),sin(a+u*4.));
    } else if (kind==blockRay || kind==lampBeam || kind==rocketFlame) {
        float u=uv.y;
        vec2 radial=spin(id*1.5707963)*vec2(q.x,0.);
        if (kind==lampBeam) {
            p.z+=u*10.;
            // Span the cone perpendicular to its projected axis. Fade end-on
            // views into the separate lens flare instead of showing a seam.
            vec2 axis=vec2(dot(rightAxis,world[2].xyz),dot(upAxis,world[2].xyz));
            float side=length(axis);
            sprite=vec2(axis.y,-axis.x)/max(.001,side)*q.x*(.26+2.5*u);
            particle.a=smoothstep(.02,.28,side);
        } else {
            p.y+=kind==blockRay ? u*4.2 : -u*(2.45+.12*sin(t*32.));
            p.xz+=radial*(kind==blockRay ? 1.18 : mix(.34,.11,u));
        }
    } else if (kind==rocketChip) {
        p+=vec3(cos(a)*age*.55,-age*3.2,sin(a)*age*.55);
        sprite=q*vec2(.034,.092);
        particle=vec4(.37,1.,.76,1.-age);
    } else {
        sprite=q*(kind==puzzleGlow ? .69 : 1.15);
        if (kind==lampLens) particle.rgb=vec3(1.,.94,.73);
        if (kind==rocketGlow || kind==stakeGlow) particle.rgb=vec3(.18,1.,.62);
        particle.a=.72+.21*sin(t*2.38+a);
    }
    worldPoint=(world*vec4(p,1.)).xyz+rightAxis*sprite.x+upAxis*sprite.y;
    gl_Position=camera*vec4(worldPoint,1.);
}

void main() {
    float frame=time*60.;
    spriteSeed=vec2(0.);
    worldPoint=vec3(0.);
    float index=float(gl_InstanceID);
    if (kind>=tearPool) { puzzle(frame,index); return; }
    if (kind==125) {
        // Projective compression keeps the room's perspective and depth ordering
        // inside a thin interval in front of the otherwise solid entrance rock.
        vec3 p=aPosition.xyz;
        float w=portalEye.z-p.z+.36;
        vec3 pos=portalEye*w+(p-portalEye)*(portalEye.z+2.35+.36);
        gl_Position=camera*world*vec4(pos,w);
        worldPoint=p;
        uv=aAlbedoUv;
        particle=aVertexColor;
        return;
    }
    if (kind==126 || kind==127) {
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        worldPoint=vec3((uv-.5)*vec2(4.8,5.2)+vec2(0.,2.8),-2.35);
        gl_Position=camera*world*vec4(worldPoint,1.);
        return;
    }
    if (kind>=springMist) { thermalPool(frame,index); return; }
    if (kind>=hearthFlame) { hearth(frame); return; }
    if (kind>=sandRoof) { regionalWeather(frame,index); return; }
    if (kind>=chasmBed) { surfaceGloom(frame,index); return; }
    if (kind==chimney) { depthsVolume(frame,index); return; }
    if (kind>=portal) { sanctuary(frame,index); return; }
    if (kind>=crystalGlow) { crystal(frame,index); return; }
    if (kind>=supercell) { tempest(frame,index); return; }
    if (kind>=barrierScreen) { spirit(frame,index); return; }
    if (kind>=sandHaze) { pyramid(frame,index); return; }
    if (kind>=windColumn) { blizzard(frame,index); return; }
    if (kind>=bubble) { floatingWater(index); return; }
    if (kind>=lavaHaze) { thermal(frame); return; }
    if (kind>=darkMist) { depthsVolume(frame,index); return; }
    if (kind>=miasmaSmoke) { gloom(frame); return; }
    if (kind>=rootGlow) { lightroot(frame,index); return; }
    if (kind==stoneGlow || kind==stoneRing) {
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        ramp=fract(frame/life+index/float(count));
        vec2 plane=(uv-.5)*size.xy*(kind==stoneGlow ? 1.75 : .88+.21*ramp);
        vec3 center=(world*vec4(translation,1.)).xyz;
        worldPoint=center+(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
        particle=vec4(mix(primary,secondary,.5-.5*cos(tau*ramp)),1.);
        gl_Position=camera*vec4(worldPoint,1.);
        return;
    }
    if (kind>=impact && kind<=plume) {
        waterfall(frame,index);
        return;
    }
    if (kind==9) {
        vec4 point=track(motionMap,frame,gl_InstanceID);
        float phase=fract(frame/life+index/float(count));
        vec3 p=track(positionMap,phase*float(textureSize(positionMap,0).x),int(aPosition.w+.5)).xyz;
        float alpha=sampleKeys(opacity,alphaCount,vec3(1.),phase).x;
        p*=sampleKeys(sizes,scaleCount,vec3(1.),phase)*size;
        ramp=clamp(point.y/13.,0.,1.);
        particle=vec4(mix(primary,secondary,ramp),alpha*point.w);
        uv=aAlbedoUv;
        vec3 center=(world*vec4(translation+point.xyz,1.)).xyz;
        gl_Position=camera*vec4(center+(rightAxis*p.x+upAxis*p.y)*length(world[0].xyz),1.);
        return;
    }
    if (kind==sparks || kind==dust || kind==gateDust || kind==stoneDust) {
        // Stratified birth phases give a populated preview on the first frame.
        // Change the seed only on respawn, never with the frame rate.
        float clock=frame/life+(index+.5)/float(count);
        float t=fract(clock);
        vec3 random=scatter(index+17.+floor(clock)*float(count));
        vec3 p;
        float mask=1.;
        float a=tau*random.x;
        if (kind==stoneDust) {
            float angle=a+t*1.65;
            p=vec3(cos(angle),0.,sin(angle))*(.32+.7*random.y);
            p.y=(t-.5)*2.25+.4*(random.z-.5);
            mask=.56;
            ramp=t;
        } else if (kind==sparks) {
            int rows=textureSize(positionMap,0).y;
            vec4 path=track(positionMap,frame+index*7.,gl_InstanceID%rows);
            p=path.xyz;
            mask=path.w;
            ramp=clamp(p.y/13.,0.,1.);
        } else {
            if (kind==dust) p=vec3(cos(a),random.y,sin(a))*radius;
            else if (shape==3) p=vec3(cos(a),sin(a),0.)*radius;
            else p=vec3(cos(a),sin(a),0.)*radius*sqrt(random.y)*.66;
            p+=(velocity+.008*(random-.5))*t*life;
            if (kind==dust) p=mat3(orient)*p;
            ramp=t;
        }
        vec3 rgb=sampleKeys(colors,colorCount,mix(primary,secondary,ramp),t);
        float alpha=sampleKeys(opacity,alphaCount,vec3(1.),t).x;
        vec2 extent=sampleKeys(sizes,scaleCount,vec3(1.),t).xy*size.xy;
        uv=vec2(gl_VertexID&1,gl_VertexID>>1);
        vec2 plane=spin(a+2.*t)*((uv-.5)*extent);
        vec3 point=(world*vec4(translation+p,1.)).xyz;
        point+=(rightAxis*plane.x+upAxis*plane.y)*length(world[0].xyz);
        particle=vec4(rgb,alpha*mask*smoothstep(0.,.07,t)*(1.-smoothstep(.82,1.,t)));
        gl_Position=camera*vec4(point,1.);
        return;
    }
    vec3 p=aPosition.xyz;
    uv=aAlbedoUv;
    ramp=aVertexColor.g;
    if (kind==aura || kind==strand || kind==distant) {
        if (hasPath) {
            float phase=.5-.5*cos(time*tau*720./4096.);
            p=track(positionMap,phase*float(textureSize(positionMap,0).x-1),int(aPosition.w+.5)).xyz;
        }
        ramp=aVertexColor.g;
    }
    if (kind==letters) {
        float angle=index*tau/float(count)+(size.x<2. ? .43 : -.31)*time;
        p.xy=spin(angle)*p.xy;
    }
    particle=vec4(mix(primary,secondary,ramp),aVertexColor.a);
    worldPoint=(world*vec4(translation+mat3(orient)*(p*size),1.)).xyz;
    gl_Position=camera*vec4(worldPoint,1.);
}
