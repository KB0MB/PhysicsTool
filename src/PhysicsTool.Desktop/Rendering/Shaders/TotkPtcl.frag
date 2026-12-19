#version 330 core
in vec2 uv;
in vec4 particle;
in float ramp;
in vec3 worldPoint;
in vec2 spriteSeed;
uniform sampler2D positionMap, motionMap;
uniform bool dirtyWater, detailMask, droplets;
uniform sampler2D imageMap, surfaceDepth;
uniform vec3 eye;
uniform vec3 portalEye;
uniform vec2 projection;
uniform int kind;
uniform float time,visibility;
out vec4 color;
const int aura=0, strand=1, distant=2, sparks=3, dust=4, warp=5, mark=6, letters=7, gateDust=8;

vec3 tone(vec3 c) { return sqrt(max(c,vec3(0.))/(vec3(1.)+abs(c))); }

const int impact=11, mist=12, spray=13, plume=14;
const int stoneGlow=15, stoneRing=16, stoneDust=17;
const int rootGlow=18, rootAura=19, rootStripe=20, rootFall=21, rootCircle=22, rootRing=23, rootLine=24, rootMark=25;
const int miasmaSmoke=26, miasmaCrawl=27, miasmaAsh=28, miasmaSpark=29;
const int darkMist=30, paleMist=31, furnace=32, furnaceChip=33, castleHaze=34, castleAsh=35, castleSpark=36;

float softDepth(float width) {
    if (projection.y==0.) return 1.;
    float depth=texelFetch(surfaceDepth,ivec2(gl_FragCoord.xy),0).r;
    float gap=projection.y/(2.*depth-1.+projection.x)-1./gl_FragCoord.w;
    return smoothstep(0.,width,gap);
}

vec4 waterfall() {
    vec2 q=uv*2.-1.;
    if (droplets) {
        float cover=1.-smoothstep(.05,1.,dot(q,q));
        float a=cover*particle.a*visibility*softDepth(.12)*smoothstep(.3,1.8,1./gl_FragCoord.w);
        return vec4(dirtyWater ? vec3(1.,.92,.74) : vec3(.93,.98,1.),1.)*a;
    }
    float edge=1.-smoothstep(.56,1.,dot(q,q));
    float noise=texture(positionMap,uv+spriteSeed+vec2(.07,-.37)*ramp).r;
    float alpha=particle.a*visibility*edge;
    float sparkle=0.;
    if (kind==impact) {
        float mask=texture(imageMap,uv).r;
        float grain=detailMask ? texture(motionMap,uv*1.45-spriteSeed+vec2(0.,.62*ramp)).r : noise;
        sparkle=smoothstep(.65,.96,grain);
        float foam=smoothstep(.53,.86,noise*.68+grain*.52);
        alpha*=mask*(.075+.42*foam+.52*sparkle);
    } else if (kind==spray) {
        vec4 droplets=texture(imageMap,uv);
        sparkle=droplets.r;
        alpha*=droplets.a*(.10+.24*noise+.38*sparkle);
    } else {
        // HugeSmokeTexA_Alb contains four separate puff sprites.
        vec2 tile=kind==mist ? (floor(spriteSeed*2.)+uv)*.5 : uv;
        float density=texture(imageMap,tile).a;
        alpha*=density*(.16+.23*noise);
    }
    alpha*=softDepth(kind==mist || kind==plume ? 1.6 : .54);
    alpha=clamp(alpha*smoothstep(.35,2.,1./gl_FragCoord.w),0.,1.);
    vec3 water=dirtyWater ? vec3(1.,.85,.62) : vec3(.80,.94,1.);
    vec3 tint=mix(water,vec3(1.),.42*sparkle)*sqrt(clamp(particle.rgb/.75,.55,1.1));
    return vec4(tint*alpha,alpha);
}

vec4 gloom() {
    float amount=particle.a*visibility*smoothstep(.25,1.4,1./gl_FragCoord.w);
    if (kind==miasmaAsh || kind==miasmaSpark) {
        float chip=texture(imageMap,uv).r;
        float ember=exp(-24.*dot(uv-.5,uv-.5));
        float flicker=.76+.24*sin(time*5.+spriteSeed.y*30.);
        if (kind==miasmaAsh) return vec4(.012,.002,.011,.86)*chip*amount;
        float heat=amount*flicker*(chip+.37*ember);
        return vec4(vec3(1.,.055,.16)*heat,.32*heat);
    }
    // Smoke_01 stores the soft envelope in alpha and fine structure in red.
    vec2 flow=texture(positionMap,uv*.8+spriteSeed-vec2(.03,.09)*time).ra-.5;
    vec2 drift=vec2(.08*sin(uv.y*7.+time+spriteSeed.x*8.),0.);
    vec4 smoke=texture(imageMap,uv+.28*flow+drift);
    float tear=texture(motionMap,uv*vec2(3.8,1.2)+.55*flow+spriteSeed-vec2(0.,time*.22)).r;
    vec2 q=uv*2.-1.;
    float envelope=(1.-smoothstep(.5,1.,max(abs(q.x),abs(q.y))))*smoke.a;
    float wisp=smoothstep(.18,.76,smoke.r*.76+tear*.5+.4*flow.x);
    float alpha=envelope*amount*(.18+.5*tear)*softDepth(.48);
    vec3 ink=mix(vec3(.018,.002,.026),vec3(.67,.011,.118),wisp*wisp*(kind==miasmaCrawl ? .75 : .42));
    return vec4(ink*alpha,alpha);
}

vec4 lightroot() {
    float power=particle.a*visibility*exp(-max(0.,distance(worldPoint,eye)-40.)*.0026);
    vec3 tint=tone(particle.rgb);
    if (kind==rootGlow) {
        float halo=texture(imageMap,uv).r;
        power*=halo*halo*(.55+.055*sin(time*1.7))*softDepth(.5);
        tint=vec3(1.,.56,.19);
    } else if (kind==rootAura || kind==rootStripe) {
        vec2 drift=vec2(0.,time*.105);
        float noise=texture(positionMap,uv-drift).r;
        float mask=texture(motionMap,uv+drift*.5).r;
        float wave=texture(imageMap,uv+vec2(.055*(mask-.5),0.)-drift).r;
        float edge=smoothstep(.0,.14,min(uv.x,1.-uv.x));
        power*=edge*(kind==rootStripe ? wave*(1.8+noise) : wave*(.15+.24*noise)*mask);
        tint=mix(vec3(1.,.37,.04),vec3(1.,.85,.41),wave);
    } else if (kind==rootMark) {
        vec4 seal=texture(imageMap,uv);
        float glint=texture(motionMap,uv+vec2(.0,time*.06)).r;
        power*=seal.r*(.85+.35*glint)+seal.a*.09;
        tint=vec3(.25,1.,.58);
    } else if (kind==rootLine || kind==rootRing) {
        float noise=texture(motionMap,uv-vec2(time*.09,0.)).a;
        float flare=texture(imageMap,uv+vec2(.04*noise,0.)).r;
        float r=length(spriteSeed);
        float rim=exp(-pow(abs(r-.91)*45.,2.))+.7*exp(-pow(abs(r-.75)*55.,2.));
        float band=smoothstep(.55,.74,r)*(1.-smoothstep(.89,1.,r));
        power*=rim*1.9+band*(.08+2.6*flare);
        tint=vec3(.12,1.,.54);
    } else {
        power*=texture(imageMap,uv).r*(kind==rootFall ? 1.5 : 1.);
        tint=mix(vec3(.25,1.,.68),tint,.42);
    }
    power=clamp(power*smoothstep(.18,1.1,1./gl_FragCoord.w),0.,1.);
    return vec4(tint*power,.12*power);
}

const int chimney=99;
vec4 depthsVolume() {
    float alpha=visibility*particle.a;
    vec3 tint=particle.rgb;
    if (kind==darkMist || kind==paleMist) {
        vec2 drift=vec2(.003,-.005)*time;
        vec2 curl=texture(positionMap,uv*4.+drift).rg-.5;
        float field=texture(imageMap,uv*7.-drift+.29*curl).r;
        float falloff=texture(motionMap,uv).r;
        float aperture=kind==paleMist ? smoothstep(.016,.084,length(uv-.5+.013*curl)) : 1.;
        alpha*=falloff*aperture*(.2+.43*field)*softDepth(9.);
    } else if (kind==furnace || kind==chimney) {
        vec2 tile=(floor(spriteSeed*2.)+uv)*.5;
        float plume=texture(positionMap,tile).a;
        float mask=texture(imageMap,uv-.13*time).r;
        alpha*=.27*plume*mask*softDepth(1.2);
        tint=tone(tint)*vec3(.8,1.,.94);
        if (kind==chimney) tint=tone(particle.rgb);
    } else if (kind==castleHaze) {
        vec2 q=uv*2.-1.;
        alpha*=texture(imageMap,uv+.1*spriteSeed).r*(1.-smoothstep(.22,1.,dot(q,q)))*softDepth(.8);
        tint=vec3(.126,.025,.055);
    } else {
        alpha*=texture(imageMap,uv).r;
        if (kind==furnaceChip) { tint=vec3(.47,1.,.68); alpha*=10.; }
        else tint=kind==castleAsh ? vec3(.035,.002,.02) : vec3(1.,.03,.115);
    }
    return vec4(tint,1.)*clamp(alpha,0.,1.);
}

const int lavaHaze=37, lavaSmoke=38, lavaEmber=39, torchSpark=40;
vec4 thermal() {
    vec2 q=uv*2.-1.;
    float a=particle.a*visibility*smoothstep(.65,3.,1./gl_FragCoord.w);
    if (kind==lavaEmber || kind==torchSpark) {
        float glow=max(0.,1.-dot(q,q));
        float coal=texture(imageMap,uv+spriteSeed).r;
        float core=pow(glow,7.);
        vec3 tint=mix(vec3(1.,.52,.095),vec3(1.,.079,.006),ramp);
        vec3 light=tint*(.32*glow*glow+core*(1.8+coal))+.24*core*particle.rgb;
        return vec4(light*a*softDepth(.13),0.);
    }
    float edge=1.-smoothstep(.16,1.,dot(q,q));
    vec2 flow=uv+spriteSeed-vec2(.023,.054)*time;
    if (kind==lavaHaze) {
        vec2 curl=texture(positionMap,flow).rg-.5;
        float mist=texture(imageMap,uv+.18*curl).r;
        float detail=texture(motionMap,flow+.1*curl).r;
        a*=edge*softDepth(1.2)*(.055+.23*mist)*(.62+detail);
        return vec4(vec3(1.,.29,.074),.48)*a;
    }
    vec2 tile=(floor(2.*spriteSeed)+uv)*.5;
    float density=texture(positionMap,tile).a;
    float fold=texture(imageMap,flow).r;
    a*=edge*density*(.2+.36*fold)*softDepth(.9);
    vec3 soot=mix(vec3(.68,.17,.038),particle.rgb*.57,smoothstep(.04,.66,ramp));
    return vec4(soot,1.)*a;
}

const int bubble=41, burstRing=42, burstSheet=43, burstDrop=44;
uniform vec3 bubbleCenter, bubbleState;
uniform vec3 rightAxis,upAxis;
uniform sampler2D refractedScene;
uniform bool hasScene;

vec4 floatingWater() {
    vec2 q=uv*2.-1.;
    float alpha=particle.a*visibility;
    if (kind==bubble) {
        vec3 ray=normalize(worldPoint-eye);
        vec3 axis=bubbleCenter-eye;
        float along=dot(axis,ray);
        vec3 radial=(ray*along-axis)/max(.001,bubbleState.x);
        vec2 xy=vec2(dot(radial,rightAxis),dot(radial,upAxis));
        float t=bubbleState.y;
        vec2 curl=texture(positionMap,xy*.55+vec2(.033,-.087)*t).rg-.5;
        vec2 flow=texture(positionMap,xy*.91+vec2(-.041,-.058)*t+.12*curl).ba-.5;
        float r2=dot(radial,radial)+.058*curl.x+.033*flow.y;
        float edge=max(.004,fwidth(r2));
        alpha*=1.-smoothstep(1.-edge,1.+edge,r2);
        if (alpha<.001) discard;
        float z=sqrt(max(0.,1.-r2));
        vec3 n=normalize(radial-ray*z+.19*(rightAxis*(curl.x+flow.y)+upAxis*(curl.y-flow.x)));
        vec2 bend=vec2(dot(n,rightAxis),dot(n,upAxis));
        float sheen=texture(imageMap,xy*.62+.17*flow+vec2(.012,-.057)*t).r;
        float rim=pow(1.-z,2.);
        float foam=smoothstep(.68,.93,sheen)*(.25+.75*rim);
        vec3 tint=mix(vec3(.045,.39,.58),vec3(.45,.93,.97),.45+.45*n.y);
        if (hasScene) {
            vec2 pixel=gl_FragCoord.xy/vec2(textureSize(refractedScene,0));
            vec2 shift=(bend*z+.07*curl)*min(.14,.48*bubbleState.x/gl_FragCoord.w);
            vec2 sampleUv=clamp(pixel-shift,vec2(.001),vec2(.999));
            // Don't pull an occluding ledge or pillar into the bubble.
            float depth=texture(surfaceDepth,sampleUv).r;
            if (depth<gl_FragCoord.z) sampleUv=pixel;
            vec3 through=texture(refractedScene,sampleUv).rgb;
            tint=mix(through*vec3(.68,.95,1.),tint,.27+.44*rim);
        } else alpha*=.52+.46*rim;
        float glint=pow(max(0.,dot(n,normalize(-ray+vec3(-.45,.64,.08)))),54.);
        tint+=vec3(.51,.84,.96)*(rim*.85+foam*.26)+vec3(1.,1.,.92)*glint*.95;
        return vec4(tint*alpha,alpha);
    }
    if (kind==burstRing) {
        float noise=texture(imageMap,uv*1.6).r;
        alpha*=1.-smoothstep(.012,.13,abs(length(q)-.79+.13*(noise-.5)));
    } else if (kind==burstSheet) {
        vec2 offset=texture(positionMap,uv).rg-.5;
        vec4 sheet=texture(imageMap,uv+offset*.06*ramp);
        float grain=texture(motionMap,uv+spriteSeed+.2*ramp).r;
        alpha*=sheet.a*(.52+.42*grain)*(1.-smoothstep(.4,1.,dot(q,q)));
    } else alpha*=texture(imageMap,uv).a;
    alpha*=softDepth(.23);
    return vec4(mix(vec3(.5,.87,1.),vec3(1.),alpha),1.)*alpha;
}

const int windColumn=45, windTrail=46, liftSnow=47, stormWall=48, squall=49, snowfall=50, spindrift=51, windArc=52;
vec4 blizzard() {
    vec2 q=2.*uv-1.;
    float edge=1.-smoothstep(.48,1.,dot(q,q));
    float a=particle.a*visibility;
    vec3 tint=particle.rgb;
    if (kind==windArc) {
        float flow=texture(positionMap,vec2(uv.x*2.4-time*.65,uv.y*.25)+spriteSeed).r;
        float ridge=abs(q.y+.33*(flow-.45));
        float falloff=texture(imageMap,vec2(.5,clamp(ridge,.01,.99))).r;
        a*=edge*(.32+.87*flow)*(.5*falloff+exp(-12.*ridge*ridge))*softDepth(.5);
    } else if (kind==liftSnow || kind==snowfall) {
        a*=texture(imageMap,uv).r*1.45*edge;
    } else if (kind==windColumn || kind==windTrail) {
        vec2 p=uv+spriteSeed+vec2(.18*sin(uv.y*6.-time*1.6+spriteSeed.x*5.),0.);
        float broad=texture(imageMap,p*vec2(.92,.7)-vec2(.045,.76)*time).r;
        float streak=texture(positionMap,p*vec2(2.7,.48)-vec2(.04,1.5)*time).r;
        float stream=smoothstep(.38,.88,.56*broad+.56*streak);
        a*=edge*(kind==windColumn ? .06+.55*stream : 1.18*stream);
        a*=softDepth(1.2);
    } else {
        vec2 tile=kind==stormWall ? uv : (uv+floor(spriteSeed*2.))*.5;
        vec4 cloud=texture(imageMap,tile);
        float billow=texture(positionMap,uv*vec2(.9,1.6)+spriteSeed-vec2(.19,.035)*time).r;
        a*=cloud.a*edge*(.36+.97*billow)*softDepth(kind==stormWall ? 10. : 1.3);
        tint*=.79+.33*cloud.r;
    }
    float d=1./gl_FragCoord.w;
    a*=smoothstep(.55,kind==snowfall ? 2.4 : 4.,d);
    return vec4(tint,1.)*clamp(a,0.,.92);
}

const int sandHaze=53, sandGrain=54, airDust=55, sandLift=56, ventGrain=57, beamDust=58, beamGlow=59, mirrorAura=60;
vec4 pyramid() {
    vec2 q=uv*2.-1.;
    float rr=dot(q,q);
    float a=particle.a*visibility*smoothstep(.35,1.25,1./gl_FragCoord.w);
    vec3 tint=particle.rgb;
    float edge=1.-smoothstep(.34,1.,rr);
    if (kind>=beamDust) {
        float glow=texture(imageMap,uv).r;
        if (kind==mirrorAura) {
            float grain=texture(positionMap,uv*1.4+vec2(.05,-.08)*time).r;
            glow=glow*(.46+.92*grain)+.73*exp(-9.*rr);
        }
        if (kind==beamDust) glow=glow+.54*exp(-15.*rr);
        a*=edge*glow*softDepth(kind==beamDust ? .045 : .12);
        return vec4(tint*a,.14*a);
    }
    if (kind==sandHaze) {
        vec2 shift=vec2(.38*ramp,-.09*ramp);
        float puff=texture(positionMap,uv).a;
        vec2 grain=texture(imageMap,uv*1.32+spriteSeed-shift).ra;
        a*=edge*puff*(.22+.73*grain.x+.17*grain.y)*softDepth(.61);
        tint*=.88+.35*grain.y;
    } else if (kind==sandLift) {
        float wisp=texture(positionMap,uv).r;
        float tear=texture(imageMap,uv+spriteSeed-vec2(0.,ramp*1.6)).r;
        a*=edge*wisp*tear*softDepth(.35);
    } else {
        float chip=texture(positionMap,uv).a;
        float dust=texture(imageMap,uv+spriteSeed).r;
        a*=edge*(chip+exp(-8.*rr))*(.55+3.*dust)*softDepth(.04);
    }
    return vec4(tint,1.)*clamp(a,0.,.84);
}

const int barrierScreen=61, wireSpark=62, lampCone=63, lampDust=64, spiritGlow=65, spiritRing=66,
    spiritWave=67, spiritDust=68, constructDust=69, eyeGlow=70, eyeHalo=71, socketTrace=72;

vec4 spirit() {
    float t=time*2.;
    vec2 q=uv*2.-1.;
    float rr=dot(q,q);
    float a=particle.a*visibility*smoothstep(.14,.75,1./gl_FragCoord.w);
    vec3 tint=particle.rgb;
    if (kind==barrierScreen) {
        // Whole turns keep the wrap continuous where the cylinder closes.
        vec2 st=vec2(uv.x*8.,uv.y);
        vec2 warp=texture(positionMap,st+vec2(.022,-.087)*t).rg-.5;
        float field=texture(imageMap,st+warp*.085+vec2(-.04,.06)*t).r;
        float thread=texture(motionMap,st*vec2(3.,.63)-warp*.1-vec2(.018,.13)*t).r;
        float ends=min(uv.y,1.-uv.y);
        float pulse=pow(.5+.5*cos(uv.y*19.-t*1.55+warp.x),8.);
        a*=smoothstep(.02,.14,ends)*softDepth(.6);
        a*=.018+.043*field+(.09+.16*pulse)*thread*thread+.14*exp(-16.*ends);
        return vec4(tint*a,.46*a);
    }
    if (kind==socketTrace) {
        vec2 st=vec2(uv.x*2.-t*.21+spriteSeed.x,uv.y);
        vec2 bend=texture(motionMap,st*.5).rg-.5;
        float mask=texture(positionMap,vec2(st.x+t*.39,st.y)).r;
        float filament=texture(imageMap,st+bend*.13).r;
        a*=softDepth(.09)*(1.-smoothstep(.45,1.,abs(q.y)));
        a*=(.08+.8*mask)*(.72*filament+.18*exp(-26.*q.y*q.y));
        return vec4(tint*a,.08*a);
    }
    if (kind==lampCone) {
        float across=q.x/mix(.13,1.,uv.y);
        float ray=texture(imageMap,vec2(across*.5+.5,uv.y*.55-t*.04)).r;
        a*=softDepth(.42)*pow(1.-uv.y,2.)*max(0.,1.-across*across)*(.095+.23*ray);
        return vec4(tint*a,.3*a);
    }
    float edge=1.-smoothstep(.58,1.,rr);
    a*=edge*softDepth(kind==wireSpark ? .22 : .065);
    vec4 tex=texture(imageMap,uv);
    if (kind==spiritRing || kind==spiritWave) {
        vec2 curl=texture(positionMap,uv+vec2(.12,-.15)*t+spriteSeed).rg-.5;
        float filament=texture(imageMap,uv+curl*.095).r;
        if (kind==spiritRing)
            a*=filament*(.21+.92*exp(-22.*(rr-.39)*(rr-.39)));
        else a*=filament*texture(motionMap,uv+curl*.14).r;
    } else if (kind==spiritGlow || kind==eyeGlow) {
        a*=(.44*tex.r+.6*exp(-9.*rr))*(.87+.12*cos(t*2.15));
    } else if (kind==eyeHalo) a*=.47*tex.r;
    else if (kind==lampDust || kind==spiritDust) a*=tex.a*(.32+.68*tex.r);
    else if (kind==constructDust) a*=1.55*tex.r+.48*exp(-10.*rr);
    else a*=tex.r;
    return vec4(tint*a,.06*a);
}

const int supercell=73, cloudFlash=74, sheetBolt=75, strike=76, charge=77, strikeSpike=78,
    strikeSpark=79, strikeSteam=80, rainMist=81, rainFar=82, rainNear=83;
uniform float strikeFlash;

vec4 tempest() {
    float t=time*2.;
    float a=particle.a*visibility;
    vec2 q=uv*2.-1.;
    float edge=1.-smoothstep(.42,1.,dot(q,q));
    if (kind==supercell) {
        vec2 st=uv+spriteSeed+vec2(-.012,.008)*t;
        vec2 normal=texture(imageMap,st).rg*2.-1.;
        float field=texture(positionMap,st+normal*.033).r;
        vec2 tile=floor(spriteSeed*2.);
        float billow=texture(motionMap,(tile+clamp(uv+normal*.055,.012,.988))*.5).a;
        float light=clamp(.18+.26*q.y+.23*normal.y+.45*field,0.,1.);
        vec3 tint=mix(vec3(.074,.099,.17),vec3(.47,.61,.69),light);
        tint+=vec3(.13,.18,.23)*strikeFlash*billow;
        a*=edge*softDepth(54.)*smoothstep(.04,.95,billow*(.52+field));
        return vec4(tint*a,a);
    }
    if (kind==rainFar || kind==rainNear) {
        a*=texture(imageMap,uv).r*softDepth(.18);
        return vec4(vec3(.54,.72,.86)*a,.45*a);
    }
    if (kind==rainMist || kind==strikeSteam || kind==cloudFlash) {
        float veil=texture(imageMap,uv).a;
        if (kind==cloudFlash) {
            float veins=texture(motionMap,uv*2.+spriteSeed).r;
            a*=edge*veil*(.22+.42*veins)*softDepth(30.);
            return vec4(vec3(.51,.67,.94)*a,.11*a);
        }
        float grain=texture(positionMap,uv+spriteSeed+vec2(.017,.15)*t).r;
        a*=edge*veil*(.43+grain)*softDepth(kind==rainMist ? .55 : 1.);
        return vec4(vec3(.56,.7,.8)*a,a);
    }
    if (kind==strike) {
        float cap=max(0.,abs(q.y)*(1.+spriteSeed.x*.5)-spriteSeed.x*.5);
        float d=length(vec2(q.x,cap));
        float core=textureLod(imageMap,vec2(.5+.495*min(1.,d),.5),0.).r;
        float halo=exp(-4.*d)*(1.-smoothstep(.66,1.,d));
        return vec4((vec3(1.24,1.42,1.65)*core+vec3(.22,.36,.64)*halo)*a,0.);
    }
    if (kind==sheetBolt || kind==charge) {
        // Lightning_00 is a four-frame atlas.
        float tile=mod(floor(12.*ramp)+floor(spriteSeed.x*4.),4.);
        vec2 cell=vec2(mod(tile,2.),floor(tile*.5));
        vec4 arc=texture(imageMap,(cell+clamp(uv,.008,.992))*.5);
        a*=smoothstep(0.,.11,uv.y)*(1.-smoothstep(.89,1.,uv.y));
        return vec4(vec3(.61,.82,1.)*a*(arc.r+.57*arc.a),0.);
    }
    a*=texture(imageMap,uv).r;
    return vec4(particle.rgb*a*1.6,0.);
}

const int crystalGlow=88, crystalDust=89, crystalAura=90, guideBeam=91;
vec4 crystal() {
    float a=visibility*particle.a*smoothstep(.14,.65,1./gl_FragCoord.w);
    float t=time*2.;
    vec2 q=uv*2.-1.;
    vec3 tint=vec3(.12,1.,.48);
    if (kind==guideBeam) {
        vec2 st=vec2(uv.x,uv.y*.17-t*.42);
        float bend=texture(motionMap,st*.6).r-.5;
        float mask=texture(positionMap,st+vec2(bend*.09,t*.16)).r;
        float thread=texture(imageMap,st+vec2(bend*.13,0.)).r;
        a*=(.58*thread+.74*exp(-q.x*q.x*90.))*(.61+.53*mask)*(1.-smoothstep(.65,1.,abs(q.x)));
    } else {
        a*=(1.-smoothstep(.72,1.,dot(q,q)))*softDepth(.055);
        if (kind==crystalAura) {
            vec2 st=vec2(length(q),atan(q.y,q.x)/6.2831853*3.-t*.18);
            float noise=texture(motionMap,st+spriteSeed).r;
            a*=texture(imageMap,st+vec2(noise*.09,0.)).r*texture(positionMap,st).r;
        } else if (kind==crystalDust) {
            tint=vec3(.52,1.,.65);
            a*=1.7*texture(imageMap,uv).r;
        } else a*=.78*texture(imageMap,uv).r+.14*exp(-3.*dot(q,q));
    }
    return vec4(tint*a,.13*a);
}

const int portal=92, portalMotes=93, screenBeam=94, bandVeil=95, bandLine=96, sunShaft=97, forestMist=98;
vec4 sanctuary() {
    float a=visibility*particle.a;
    float t=time;
    vec3 tint=vec3(.09,1.,.61);
    float absorb=.25;
    if (kind==portalMotes) {
        a*=texture(imageMap,uv).r*1.55;
        tint=mix(vec3(.38,1.,.73),vec3(.18,.87,1.),ramp);
    } else if (kind==portal) {
        vec2 drift=texture(positionMap,uv*1.4-vec2(.06,.17)*t).rg-.5;
        vec4 squares=texture(imageMap,uv+drift*.045-vec2(0.,.12*t));
        float field=texture(motionMap,uv*2.+drift*.08+vec2(.03,-.19)*t).r;
        tint=mix(vec3(.025,.74,.97),vec3(.08,1.,.48),squares.r);
        a*=(.13+.43*squares.r+.18*squares.a)*(.72+.65*field)*softDepth(.25);
        vec2 edge=min(uv,1.-uv);
        // Feather both the outer border and the inner opening into the back seal.
        float aperture=length((uv-vec2(.5,.61))*vec2(1.,1.38));
        a*=smoothstep(.0,.17,edge.x)*smoothstep(.0,.19,edge.y)*smoothstep(.16,.31,aperture);
        absorb=.69;
    } else if (kind==screenBeam) {
        float flow=texture(positionMap,uv*vec2(1.,3.)-vec2(.23*t,0.)).r;
        float scan=texture(imageMap,uv+vec2(0.,flow*.07-.18*t)).r;
        float beam=texture(motionMap,uv).r;
        a*=sin(3.141593*clamp(uv.y,0.,1.))*(.06+.62*beam)*(.42+.61*scan+.28*flow);
    } else if (kind==bandVeil || kind==bandLine) {
        vec2 q=uv*vec2(3.,1.)+vec2(t*.035,0.);
        vec2 flow=texture(positionMap,q).rg-.5;
        float wave=texture(imageMap,q+flow*.11-vec2(t*.09,0.)).r;
        float edge=1.-smoothstep(.6,1.,abs(uv.y*2.-1.));
        a*=edge*(kind==bandLine ? .54*wave : .18*wave+.045);
        tint=mix(vec3(.17,.86,.83),vec3(.42,1.,.44),wave);
    } else if (kind==sunShaft) {
        vec2 drift=vec2(t*.024,t*.015);
        float cloud=texture(positionMap,uv*.67+drift).r;
        float noise=texture(imageMap,uv*vec2(2.,.24)-drift).r;
        float rays=texture(motionMap,uv).r;
        vec2 q=uv*2.-1.;
        float edge=(1.-smoothstep(.45,1.,abs(q.x)))*(1.-smoothstep(.55,1.,abs(q.y)));
        a*=edge*(.065+.31*rays)*(.5+.62*cloud+.52*noise)*softDepth(1.2);
        a*=smoothstep(.35,2.,distance(worldPoint,eye));
        tint=particle.rgb*vec3(1.,.98,.74);
    } else {
        vec2 d=vec2(.006,-.004)*t;
        vec2 swirl=texture(positionMap,uv*3.+d).rg-.5;
        float field=texture(imageMap,uv*6.-d+swirl*.24).r;
        a*=(.2+.49*field)*smoothstep(0.,.055,spriteSeed.x)*softDepth(9.);
        tint=particle.rgb;
        absorb=1.;
    }
    return vec4(tint*a,absorb*a);
}

const int chasmBed=100, chasmRibbon=101, chasmSmoke=102, chasmSpark=103, gloomCoil=104, gloomHaze=105, groundSpark=106;
const int sandRoof=107, sandWall=108, sandGust=109, airborneSand=110, snowSquall=111, snowDistant=112, snowLocal=113;
const int hearthFlame=114, hearthGlow=115, hearthEmber=116, hearthSmoke=117, signalSmoke=118;
const int springMist=119, springPlume=120, springDistant=121, caveSteam=122, springBubble=123, tableSteam=124;

vec4 fireAndSteam() {
    vec2 q=uv*2.-1.;
    float r2=dot(q,q);
    float a=visibility*particle.a;
    if (kind==hearthFlame) {
        // Two rising texture scales break up the outer mantle independently
        // of the bright core. Keep the foot fixed on the fuel.
        float h=uv.y;
        vec2 scroll=vec2(.04,-.97)*time;
        vec2 curl=texture(positionMap,uv*vec2(1.3,.85)+spriteSeed+scroll).rg-.5;
        vec2 st=uv+vec2(.21,.065)*curl*h;
        float streak=texture(imageMap,st*vec2(1.2,.75)+1.37*scroll+spriteSeed).r;
        float x=abs(2.*st.x-1.+.14*sin(h*8.-time*9.+spriteSeed.y*6.)*h);
        float fuel=1.-smoothstep(.0,1.,x);
        float heat=fuel*(.91+.48*curl.y+.36*streak)-h*(.93+.18*curl.x);
        a*=smoothstep(.04,.22,heat)*smoothstep(.0,.14,h)*(1.-smoothstep(.71,1.,h))*ramp;
        vec3 fire=mix(vec3(1.,.16,.013),vec3(1.,.62,.065),smoothstep(.02,.48,heat));
        fire=mix(fire,vec3(1.,.96,.59),smoothstep(.46,.94,heat));
        return vec4(fire*a,a*.93);
    }
    if (kind==hearthGlow || kind==hearthEmber) {
        bool ember=kind==hearthEmber;
        a*=exp(-(ember ? 3.4 : 4.8)*r2)*(1.-smoothstep(.6,1.,r2));
        if (ember) return vec4(mix(vec3(1.45,.91,.24),vec3(1.,.12,.01),ramp)*a,a*.47);
        return vec4(vec3(.42,.14,.024)*a,a*.045);
    }
    if (kind==springBubble) {
        float rim=1.-smoothstep(.04,.27,abs(r2-.55));
        a*=.52*rim*clamp(.48+.58*q.y-.39*q.x,0.,1.)*softDepth(.07);
        return vec4(.96,1.,1.,1.)*a;
    }
    bool atlas=kind==signalSmoke || kind==tableSteam;
    vec2 st=atlas ? (floor(spriteSeed*2.)+uv)*.5 : uv;
    float mask=atlas ? texture(imageMap,st).a : texture(imageMap,st).r;
    float swirl=texture(positionMap,uv*1.33+spriteSeed+vec2(.14,-.51)*ramp).r;
    float density=(.26+.74*mask)*(.43+.57*swirl);
    a*=density*(1.-smoothstep(.04,1.,r2));
    vec3 tint;
    if (kind==hearthSmoke || kind==signalSmoke) {
        tint=kind==signalSmoke ? vec3(.76,.78,.82) : mix(vec3(.37,.29,.24),vec3(.27,.26,.26),ramp);
        a*=(kind==signalSmoke ? .54 : .41)*softDepth(.34);
    } else {
        tint=mix(vec3(.88,.94,.98),sqrt(max(particle.rgb,vec3(0.))),.48);
        float opacity=kind==springMist ? .39 : kind==caveSteam ? .48 : kind==springDistant ? .22 : .35;
        a*=opacity*softDepth(kind==tableSteam ? .5 : 2.8);
    }
    return vec4(tint,1.)*a;
}

vec4 surfaceGloom() {
    float a=visibility*particle.a;
    vec3 tint;
    if (kind==chasmSpark || kind==groundSpark) {
        vec2 q=uv*2.-1.;
        float chip=texture(imageMap,uv).r;
        a*=max(chip,.69*exp(-6.*dot(q,q)))*(1.-smoothstep(.43,1.,dot(q,q)));
        tint=mix(vec3(.75,.001,.092),vec3(1.32,.16,.19),spriteSeed.x);
        return vec4(tint*a,.25*a);
    }
    vec2 drift=vec2(.023,-.11)*time;
    if (kind==gloomHaze) {
        vec2 q=uv*2.-1.;
        float vapor=texture(positionMap,uv+drift*.31).r*texture(imageMap,uv).r;
        a*=vapor*(1.-smoothstep(.1,1.,dot(q,q)))*softDepth(.85);
        tint=vec3(.17,.004,.042);
    } else {
        vec2 curl=texture(positionMap,uv*1.67+drift+spriteSeed).rg-.5;
        vec2 flow=texture(motionMap,uv*.83-drift*.65).rg-.5;
        float ridge=texture(imageMap,uv+drift+curl*.095+flow*.062).r;
        float detail=texture(positionMap,uv*2.8+flow*.16+drift*1.8).r;
        float density=smoothstep(.08,.82,ridge+.38*detail);
        float edge=sin(clamp(uv.x,.0,1.)*3.14159);
        bool dark=kind==chasmSmoke && particle.r<.1;
        tint=mix(vec3(.022,.002,.019),vec3(.79,.003,.105),density*density*(dark ? .19 : .94));
        if (kind==gloomCoil) {
            a*=.44+.56*density;
            tint+=vec3(.29,.01,.055)*pow(detail,3.);
        } else if (kind==chasmBed) {
            a*=(1.-smoothstep(.22,.5,ramp))*(.39+.57*density);
        } else {
            float taper=smoothstep(.0,.11,ramp)*(1.-smoothstep(.15,1.,ramp))*smoothstep(.0,.18,edge);
            a*=taper*(.18+.58*density)*(dark ? .87 : .78);
        }
        a*=softDepth(.6)*smoothstep(.45,2.8,distance(worldPoint,eye));
    }
    return vec4(tint,1.)*clamp(a,0.,1.);
}

vec4 regionalWeather() {
    float a=visibility*particle.a;
    vec2 q=uv*2.-1.;
    vec2 drift=vec2(.037,.012)*time;
    vec3 tint;
    if (kind==sandRoof || kind==sandWall) {
        vec2 billow=texture(positionMap,uv*2.+drift).rg-.5;
        float noise=texture(imageMap,uv*1.75+.14*billow-drift).r;
        float mask=texture(motionMap,uv).r;
        float rim=1.-smoothstep(.44,1.,max(abs(q.x),abs(q.y)));
        // A sheet seen edge-on otherwise draws a straight line across the sky.
        vec3 ray=worldPoint-eye;
        float grazing=abs(ray.y)/max(length(ray),.01);
        if (kind==sandRoof) a*=smoothstep(.015,.24,grazing);
        a*=smoothstep(55.,235.,length(ray))*rim*(.16+.64*noise)*(.41+.59*mask)*softDepth(18.);
        tint=mix(vec3(.54,.32,.14),vec3(.89,.72,.47),noise);
    } else if (kind==sandGust || kind==snowSquall) {
        bool snow=kind==snowSquall;
        vec2 tile=(floor(spriteSeed*2.)+uv)*.5;
        float smoke=snow ? texture(positionMap,uv).r : texture(imageMap,tile).a;
        float noise=snow ? texture(imageMap,uv+spriteSeed+drift).r : texture(positionMap,uv+spriteSeed+drift).r;
        a*=(1.-smoothstep(.08,1.,dot(q,q)))*(.22+.72*smoke)*(.3+.7*noise)*softDepth(5.);
        tint=snow ? vec3(.79,.86,.93) : mix(vec3(.63,.43,.21),vec3(.91,.74,.49),noise);
    } else {
        bool snow=kind!=airborneSand;
        float flake=snow ? texture(imageMap,uv).r : texture(imageMap,uv*.5).a;
        a*=max(.37,flake)*(1.-smoothstep(.18,1.,dot(q,q)))*softDepth(.13);
        tint=snow ? sqrt(particle.rgb)*1.18 : vec3(1.,.79,.45);
    }
    return vec4(tint,1.)*clamp(a,0.,1.);
}

const int tearPool=128, tearMotes=129, goalLights=130, goalSwirl=131, blockRing=132, blockRay=133,
    puzzleGlow=134, leaves=135, twinkle=136, startTrail=137, lampLens=138, lampBeam=139,
    fanWind=140, wingTip=141, rocketFlame=142, rocketGlow=143, rocketChip=144,
    shockGlow=145, shockArc=146, hoverRing=147, hoverWind=148, stakeGlow=149;
vec4 puzzle() {
    vec2 q=uv*2.-1.;
    float r=length(q), t=time*2.;
    vec3 tint=particle.rgb;
    float a=particle.a, absorb=.12;
    if (kind==tearPool) {
        if (r>1.) discard;
        vec2 n=texture(imageMap,uv+vec2(.053,.021)*t).rg+
               texture(imageMap,uv.yx*1.42-vec2(.036,.027)*t).gr-1.;
        float d=length(q+.07*n);
        float streak=texture(motionMap,uv*1.8+.21*n+t*.025).r;
        float wave=sin(32.*d-3.8*t+streak*4.);
        vec3 N=normalize(vec3(n.x,1.,n.y)+vec3(q.x,0.,q.y)*wave*.11);
        float glint=max(0.,dot(reflect(normalize(worldPoint-eye),N),normalize(vec3(.36,1.,-.27))));
        vec3 body=mix(vec3(.018,.19,.23),vec3(.35,.79,.78),.26+.42*d+.16*wave+.15*streak);
        float rim=exp(-abs(d-.89)*50.)+.54*exp(-abs(d-.73)*64.);
        tint=body+vec3(1.,.83,.42)*(rim*(.31+.52*streak)+pow(glint,38.));
        a=(1.-smoothstep(.87,1.,d))*.93;
        return vec4(tint*a,a)*visibility;
    }
    vec4 tex=texture(imageMap,uv);
    if (kind==goalSwirl) {
        a*=tex.r*.69*smoothstep(.48,.79,r)*(1.-smoothstep(.88,1.,r));
    } else if (kind==leaves) {
        a*=tex.a*(1.-smoothstep(.72,1.,r));
        tint*=.32+tex.rgb;
        absorb=.7;
    } else if (kind==twinkle) {
        vec2 cell=vec2(mod(floor(16.*ramp),4.),floor(4.*ramp));
        a*=(texture(imageMap,(cell+uv)*.25).r+.72*exp(-abs(q.x*q.y)*72.))*(1.-smoothstep(.12,1.,r));
    } else if (kind==startTrail) {
        a*=(.4+.6*tex.r)*exp(-5.*abs(q.x))*(1.-abs(q.y));
    } else if (kind==blockRing || kind==hoverRing || kind==hoverWind) {
        float band=exp(-abs(r-.77)*33.);
        a*=kind==hoverWind ? tex.r*.27*(1.-smoothstep(.65,1.,r)) : band*(.7+tex.r);
    } else if (kind==blockRay || kind==lampBeam || kind==rocketFlame) {
        float u=uv.y, edge=1.-abs(q.x);
        float f=texture(imageMap,vec2(uv.x,uv.y-t*(kind==rocketFlame ? 1.7 : .14))).r;
        if (kind==rocketFlame) {
            float core=1.-smoothstep(.15,.68,abs(q.x)+u*.51);
            tint=mix(vec3(.018,.89,.48),vec3(.89,1.,.86),core);
            a*=smoothstep(.03,.56,edge)*(1.-smoothstep(.39,1.,u+.32*(f-.5)))*(.62+.59*f);
            absorb=.48;
        } else {
            tint=kind==lampBeam ? vec3(1.,.94,.74) : vec3(1.,.78,.24);
            a*=edge*edge*(1.-u)*(.13+.22*f)*softDepth(.45);
        }
    } else if (kind==fanWind || kind==wingTip || kind==shockArc) {
        a*=(1.-abs(q.x))*sin(3.14159*uv.y)*(.49+.8*tex.r);
    } else {
        float halo=exp(-5.*r*r), core=exp(-48.*r*r);
        a*=(.31*halo+.61*tex.r+core)*(1.-smoothstep(.58,1.,r));
        if (kind==rocketChip) a*=.66;
        if (kind==goalLights) tint+=vec3(.37,.33,.24)*core;
    }
    return vec4(tint,absorb)*(a*visibility*softDepth(.08));
}

// Shared local contour for the projected room, back plate and animated flame.
// A flat sill clips the room but never emits a horizontal bar of light.
float aperture(vec2 p) {
    float crown=max(0.,p.y-2.71);
    float d=length(vec2(p.x,crown*.97))-.035*sin(6.*p.y+2.*p.x);
    vec2 v=p-vec2(0.,time*.62);
    float flicker=sin(12.*v.x+6.*v.y+1.6*sin(v.y*4.+v.x*3.))
        +.54*sin(18.*v.y-19.*v.x+sin(11.*v.x))+.36*sin(39.*v.x+27.*v.y);
    return (d+(.026+.069*smoothstep(2.,4.,p.y))*flicker)/1.32;
}

void main() {
    if (kind>=tearPool) { color=puzzle(); return; }
    if (kind==125) {
        if (worldPoint.z> -2.35) discard;
        vec2 hit=mix(portalEye.xy,worldPoint.xy,(portalEye.z+2.35)/(portalEye.z-worldPoint.z));
        float r=aperture(hit);
        if (hit.y<.38 || r>1.) discard;
        vec3 stone=texture(imageMap,uv).rgb;
        float sun=max(dot(particle.xyz,vec3(-.35,.88,.32)),0.);
        vec3 lit=stone*(.55+.5*sun)*vec3(.85,1.,.96);
        lit=mix(lit,vec3(.13,.34,.31),smoothstep(8.,110.,-worldPoint.z)*.86);
        lit=lit*vec3(.44,.82,.54)+vec3(.009,.11,.049)+vec3(.005,.29,.11)*smoothstep(.72,1.,r);
        color=vec4(lit,1.)*visibility;
        return;
    }
    if (kind==127) {
        float r=aperture(worldPoint.xy);
        if (worldPoint.y<.38 || r>1.) discard;
        color=vec4(vec3(.025,.09,.088)+vec3(.02,.21,.14)*smoothstep(.65,1.,r),1.)*visibility;
        return;
    }
    if (kind==126) {
        float r=aperture(worldPoint.xy);
        vec2 plume=worldPoint.xy*vec2(1.04,.46)-vec2(.08,.37)*time;
        float n=texture(imageMap,plume).r+.48*texture(imageMap,plume*2.39-vec2(0.,time*.24)).r;
        float d=abs(r-1.);
        float lift=smoothstep(.4,3.8,worldPoint.y);
        float core=1.-smoothstep(.006,.046+fwidth(r),d);
        float smoke=exp(-d*(9.-4.*lift))*(.15+n);
        float fire=1.-smoothstep(.01,.126,d-n*(.037+.16*lift));
        float fade=smoothstep(.36,.48,worldPoint.y)*(1.-smoothstep(4.65,5.34,worldPoint.y))
            *(1.-smoothstep(2.,2.38,abs(worldPoint.x)));
        vec3 jade=vec3(.004,.56,.43)*smoke+vec3(.07,.81,.065)*fire+vec3(.49,.92,.088)*core;
        color=vec4(jade,.31*smoke+.23*fire)*(visibility*fade);
        return;
    }
    if (kind>=hearthFlame) { color=fireAndSteam(); return; }
    if (kind>=sandRoof) { color=regionalWeather(); return; }
    if (kind>=chasmBed) { color=surfaceGloom(); return; }
    if (kind==chimney) { color=depthsVolume(); return; }
    if (kind>=portal) { color=sanctuary(); return; }
    if (kind>=crystalGlow) { color=crystal(); return; }
    if (kind>=supercell) { color=tempest(); return; }
    if (kind>=barrierScreen) { color=spirit(); return; }
    if (kind>=sandHaze) { color=pyramid(); return; }
    if (kind>=windColumn) { color=blizzard(); return; }
    if (kind>=bubble) { color=floatingWater(); return; }
    if (kind>=lavaHaze) { color=thermal(); return; }
    if (kind>=darkMist) { color=depthsVolume(); return; }
    if (kind>=miasmaSmoke) { color=gloom(); return; }
    if (kind>=rootGlow) { color=lightroot(); return; }
    if (kind>=impact && kind<=plume) {
        color=waterfall();
        return;
    }
    float phase=time/4096.;
    vec3 tint=tone(particle.rgb);
    float light=particle.a;
    if (kind==stoneGlow) {
        float d=length(uv*2.-1.);
        light=(texture(imageMap,uv).r*.36+exp(-4.*d*d)*.38)*(1.-smoothstep(.72,1.,d));
        tint=particle.rgb*vec3(2.45,1.98,1.48)*(.86+.12*sin(time*2.));
    } else if (kind==stoneRing) {
        vec2 q=uv*2.-1.;
        float r=length(q);
        float a=atan(q.y,q.x)/6.2831853;
        float noise=texture(imageMap,vec2(3.*a+time*.061,r-.17*time)).r;
        float line=(r-.69+.14*noise)*9.;
        light=sin(ramp*3.14159)*(.04+.38*noise)*exp(-line*line);
        tint=vec3(1.,.73,.19);
    } else if (kind==stoneDust) {
        light*=texture(imageMap,uv).r*(1.-smoothstep(.14,.68,length(uv*2.-1.)));
        tint=vec3(1.,.84,.36);
    } else if (kind<=distant) {
        float falloff=particle.a*smoothstep(0.,.1,ramp)*(1.-smoothstep(.88,1.,ramp));
        // Soften both planes of the crossed strip as they turn edge on.
        vec3 n=cross(dFdx(worldPoint),dFdy(worldPoint));
        float facing=abs(dot(normalize(eye-worldPoint),n))/max(length(n),1.e-10);
        falloff*=smoothstep(.015,.32,facing);
        falloff*=softDepth(.72);
        float width=max(0.,1.-abs(uv.x*2.-1.));
        vec3 jade=mix(vec3(.025,.76,1.),vec3(.038,1.,.21),smoothstep(.24,.68,ramp));
        if (kind==aura) {
            float haze=texture(imageMap,vec2(uv.x,uv.y*3.-phase*652.)).r;
            light=falloff*width*(.21+.38*haze);
        } else {
            float ribbon=texture(imageMap,vec2(uv.x,uv.y*2.+phase*1100.)).r;
            float arc=abs(uv.x-.5-.17*sin(uv.y*27.+phase*5800.));
            float streak=1.-smoothstep(.01,.047+fwidth(uv.x),arc);
            light=falloff*(.19*width+.84*ribbon+.52*streak)*smoothstep(0.,.32,width);
            if (kind==distant) light*=1.44;
        }
        tint=jade*(.94+.26*tint);
    } else if (kind==warp) {
        vec4 veil=texture(imageMap,uv+vec2(0.,phase*345.));
        float flare=texture(imageMap,uv*1.57-vec2(phase*105.,phase*271.)).a;
        light*=.035+.13*veil.r+.085*flare;
    } else if (kind==mark) {
        vec4 seal=texture(imageMap,uv);
        float scan=.5+.5*sin(uv.y*11.-time*2.6);
        float halo=textureLod(imageMap,uv,3.6).a;
        light=seal.r*(.62+.25*scan)+.21*seal.a+.34*halo;
        tint=vec3(.05,1.,.46)+vec3(.24,0.,.19)*seal.r;
    } else if (kind==letters) {
        vec4 glyph=texture(imageMap,uv);
        light=.23*glyph.r+.72*smoothstep(.39,.81,glyph.a);
        tint=vec3(.25,1.,.57);
    } else if (kind==10) {
        light*=.12+.32*texture(imageMap,uv).a;
    } else if (kind==9) {
        vec4 rune=texture(imageMap,uv);
        // RGB encodes stroke progression and has a solid border. Only alpha
        // carries the calligraphy, including strokes along the atlas edges.
        float stroke=smoothstep(.045,.60,rune.a);
        light*=stroke*(.72+.24*sin(rune.r*5.-time*1.7))+.17*rune.a;
        tint=mix(vec3(.35,1.,.48),vec3(.33,.95,1.),ramp);
    } else {
        float fleck=texture(imageMap,uv).r;
        float centre=max(0.,1.-length(uv*2.-1.));
        light*=fleck*1.42+centre*centre*.4;
        if (kind==sparks) tint=mix(vec3(.19,1.,.54),vec3(.18,.92,1.),ramp);
    }
    // The spiral has translucent body as well as emission. Pure addition
    // turns both the green and cyan strands white against a bright sky.
    float energy=clamp(visibility*light,0.,1.);
    float absorb=kind<=distant ? .72 : kind==9 ? .38 : 0.;
    color=vec4(tint*energy,absorb*energy);
}
