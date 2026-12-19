#version 330 core
uniform sampler2D imageMap,detailMap;
uniform int kind;
uniform float time,phase,visibility;
uniform vec3 tint,size;
uniform sampler2D sceneDepth;
uniform bool projectLamp;
uniform mat4 clipToLamp;
in vec3 firePoint;
in vec2 uv;
in float alpha;
out vec4 color;
const int pad=0, motes=1, shaft=2, rays=3, barrier=4, traces=5, scan=6, barrierDust=7, standby=8,
    haze=9, ember=10, blight=11, vortex=12, veil=13, iris=14, corona=15, flare=16, charge=17, seal=18,
    consoleRing=19, consoleGlow=20, stream=21, corruption=22, warp=23, fountain=24, spray=25,
    alarm=26, beam=27, emitterGlow=28, halo=29, cascade=30, wake=31, splash=32, jet=33,
    wind=34, gust=35, rotor=36, windShell=37, cannonShield=38, cannonLens=39,
    plume=40, smoke=41, ejecta=42, heat=43, cinder=44, lava=45, spatter=46, flame=47,
    tailFire=48, searchCone=49, searchLens=50, vent=51,
    sandWall=52, footDust=53, weakFoot=54, arc=55, electrode=56, strike=57, lockOn=58,
    generator=59, beamos=60, ion=61, sandGust=62, impact=63, hotSand=64,
    fallCrest=65, fallSplash=66, fallMist=67, fallFoam=68, fallDrop=69,
    springSteam=70, fume=71, moltenBurst=72, updraftAsh=73, ashCloud=74, basinGlow=75, poolBurst=76, ashFall=77;
const float tau=6.2831853;

void main() {
    float t=time+phase*4.;
    vec2 q=uv*2.-1.;
    float r=length(q);
    vec3 hue=tint/max(.001,max(max(tint.x,tint.y),tint.z));
    float light=0.,opacity=0.;
    if (kind==springSteam || kind==fume || kind==ashCloud) {
        vec2 st=uv*.81+.095;
        vec2 curl=texture(detailMap,st+firePoint.xy-vec2(.021,.047)*t).rg-.5;
        float grain=texture(imageMap,st+.16*curl).r;
        float edge=1.-smoothstep(.14,1.,length(q+.29*curl));
        float weight=alpha*visibility*edge;
        vec3 base;
        if (kind==springSteam) {
            float strands=texture(imageMap,st*1.64+firePoint.xy+.23*curl-vec2(.015,.04)*t).r;
            weight*=.255*(.21+.51*grain+.28*strands);
            base=mix(vec3(.72,.86,.89),hue,.48);
        } else if (kind==fume) {
            weight*=.47*(.26+.74*grain);
            base=mix(vec3(1.45,.32,.042),vec3(.235,.171,.173),smoothstep(.0,.62,firePoint.z));
        } else {
            weight*=.62*(.16+.84*grain);
            base=mix(vec3(.092,.067,.064),vec3(.41,.32,.28),grain+.23*curl.y);
        }
        color=vec4(base*weight,weight);
        return;
    } else if (kind==basinGlow) {
        float noise=texture(imageMap,uv+firePoint.xy+vec2(.037,.02)*t).r;
        float ring=abs(r+.13*(noise-.5)-.67);
        float pulse=(1.-smoothstep(.02,.14,ring))*(1.-firePoint.z);
        light=pulse*(.37+noise)+exp(-6.*r*r)*.44;
        hue=vec3(1.,.43,.046);
    } else if (kind==moltenBurst || kind==poolBurst || kind==updraftAsh || kind==ashFall) {
        float core=exp(-9.*r*r);
        float flicker=.8+.2*sin(firePoint.x*45.+time*11.);
        if ((kind==updraftAsh || kind==ashFall) && firePoint.x>.42) {
            float chip=texture(imageMap,uv).r;
            float a=visibility*alpha*(1.-smoothstep(.33,.97,r))*(.63+.34*chip);
            color=vec4(mix(vec3(.56,.12,.018),vec3(.12,.076,.073),firePoint.z),1.)*a;
            return;
        }
        float hot=kind==updraftAsh ? .28 : kind==ashFall ? .54 : 1.;
        light=hot*flicker*(2.7*core+.48*(1.-smoothstep(.31,1.,r)));
        hue=mix(vec3(.91,.055,.002),vec3(1.,.91,.33),core*(1.-.61*firePoint.z));
        opacity=.47;
    } else if (kind>=fallCrest && kind<=fallDrop) {
        float a;
        float white;
        if (kind==fallDrop) {
            a=.81*(1.-smoothstep(.1,.97,r));
            white=1.;
        } else {
            vec2 flow=uv*1.45+firePoint.xy+vec2(.06,-.18)*t;
            vec2 noise=texture(detailMap,flow).ra-.5;
            if (kind==fallFoam) {
                if (size.z<0.) r=max(abs(q.x),abs(q.y));
                float dist=r+.17*noise.x+.07*noise.y;
                float cloud=texture(imageMap,uv*2.3+firePoint.xy+noise*.26-.06*t).r;
                float ring=1.-smoothstep(.04,.23,abs(dist-.67));
                float churn=smoothstep(.25,.69,cloud+.23*noise.y);
                a=(.10+.31*churn+.30*ring)*(.45+.55*churn)*(1.-smoothstep(.58,.99,r));
                if (size.z<0.) a*=smoothstep(.42,.66,r);
                white=.55+.45*churn;
            } else {
                float froth=texture(imageMap,uv+.135*noise).r;
                float weight=kind==fallSplash ? .61 : kind==fallCrest ? .28 : .17;
                a=weight*(.15+.85*froth)*(1.-smoothstep(.18,1.,r));
                white=clamp(froth+.23+.23*noise.y,0.,1.);
            }
        }
        a*=alpha*visibility;
        vec3 water=mix(vec3(.39,.65,.78),vec3(.98,1.,1.),white);
        color=vec4(water*a,a);
        return;
    } else if (kind==sandWall || kind==footDust || kind==sandGust) {
        vec2 flow=firePoint.xy+vec2(-t*.041,t*.012);
        float grain=texture(imageMap,uv*.83+flow).r;
        float swirl=texture(detailMap,uv*1.36-flow.yx+grain*.13).r;
        float soft=1.-smoothstep(.18,1.,r);
        float dust=soft*(.18+.61*grain+.49*swirl);
        if (kind==sandWall) {
            float curl=texture(imageMap,uv*vec2(.41,1.2)+flow*.7+swirl*.18).a;
            float shape=1.-r*r+.46*(grain-.5)+.64*(curl-.5);
            float base=(1.-smoothstep(.36,.7,uv.y))*(.38+.35*swirl);
            dust=(base+smoothstep(.19,.67,shape)*(.12+.88*smoothstep(.31,.77,curl*.62+swirl*.38)))*soft;
            grain=curl*1.4-.28;
        }
        if (kind==sandGust) dust*=.57*(1.-abs(q.y));
        vec3 sand=mix(vec3(.28,.145,.075),vec3(1.,.805,.48),.35*grain+.28*uv.y+.25*swirl);
        float density=clamp(dust*alpha*visibility*(kind==sandWall ? .87 : .49),0.,.82);
        color=vec4(sand,1.)*density;
        return;
    } else if (kind==impact || kind==hotSand) {
        float sprite=texture(imageMap,uv).r;
        hue=kind==impact ? mix(vec3(.32,.17,1.),vec3(.87,.9,1.),exp(-r*r*17.)) : hue;
        light=(sprite+exp(-r*r*21.))*(1.-smoothstep(.54,1.,r))*1.5;
        if (kind==impact) light*=smoothstep(-.17,.03,q.y);
    } else if (kind==weakFoot) {
        float pulse=texture(imageMap,vec2(uv.x*3.-time*.18,uv.y)).r;
        float wrap=texture(detailMap,vec2(uv.x*4.,uv.y-t*.08)).r;
        float seam=abs(q.y-.15*sin(uv.x*tau*3.+t*3.)-.22*(pulse-.5));
        hue=mix(vec3(1.,.009,.075),vec3(1.,.43,.57),exp(-23.*seam));
        light=(.21+.51*pulse+.33*wrap)*(1.-smoothstep(.1,1.,seam))+1.62*exp(-22.*seam);
        opacity=.32;
    } else if (kind==arc || kind==strike || kind==ion || kind==beamos) {
        float d=abs(q.y);
        float core=exp(-d*(kind==beamos ? 20. : 13.));
        float noise=kind==ion ? .65 : texture(imageMap,vec2(uv.x*6.-time*2.,uv.y)).r;
        vec3 plasma=kind==ion ? vec3(.08,1.,.24) : kind==beamos ? vec3(.04,.29,1.) : vec3(.3,.12,1.);
        hue=mix(plasma,vec3(.86,.99,1.),core);
        light=(core*3.6+exp(-d*3.8)*(.46+noise))*(1.-smoothstep(.75,1.,d));
    } else if (kind==electrode || kind==generator) {
        float core=exp(-r*r*34.);
        float glow=kind==generator ? .52 : texture(imageMap,uv).r;
        hue=mix(kind==generator ? hue : vec3(.34,.18,1.),vec3(.79,1.,1.),core);
        light=(core*1.78+glow*.54+exp(-r*r*6.)*.32)*(1.-smoothstep(.38,1.,r));
    } else if (kind==lockOn) {
        float ring=texture(imageMap,uv).r;
        hue=vec3(.42,.21,1.);
        light=(ring+.82*exp(-abs(r-.74)*53.)+.16+1.35*exp(-r*r*3.))*(1.-smoothstep(.86,1.,r));
    } else if (kind==searchCone) {
        float streak=texture(imageMap,vec2(uv.x*4.+.11*t,uv.y)).r;
        float band=pow(.5+.5*sin(uv.y*22.-time*4.),6.);
        float edge=pow(clamp(alpha,0.,1.),5.);
        float beam=(.086+.026*streak+.105*edge+.025*band)*(1.-smoothstep(.88,1.,uv.y));
        float spot=0.;
        if (projectLamp) {
            vec2 screen=gl_FragCoord.xy/vec2(textureSize(sceneDepth,0));
            float depth=texture(sceneDepth,screen).r;
            vec4 h=clipToLamp*vec4(screen*2.-1.,depth*2.-1.,1.);
            vec3 local=h.xyz/max(.000001,h.w);
            float y=-local.y-.36;
            float radius=mix(.19,size.x,clamp(y/size.y,0.,1.));
            float d=length(local.xz-y*firePoint.xy)/radius;
            spot=(1.-smoothstep(.78,1.,d)+.73*exp(-48.*abs(d-.91)))*
                smoothstep(.2,1.,y)*(1.-smoothstep(.98,1.04,y/size.y));
        }
        color=vec4(vec3(1.,.24,.055)*beam+vec3(.64,.23,.04)*spot,.34*(beam+spot))*visibility;
        return;
    } else if (kind==searchLens) {
        light=exp(-9.*r*r)*2.65;
        hue=vec3(1.,.36,.105);
    } else if (kind==plume || kind==smoke || kind==heat || kind==vent) {
        vec2 st=uv*.88+.06;
        vec2 swirl=texture(detailMap,st+firePoint.xy-vec2(.016,.029)*t).rg-.5;
        float cloud=texture(imageMap,st+swirl*.076).r;
        float density=1.-smoothstep(.21,1.,length(q+.17*swirl));
        float a=visibility*alpha*density*(.28+.72*cloud);
        if (kind==heat || kind==vent) {
            vec3 mist=kind==vent ? vec3(.88,.71,.56) : vec3(1.,.225,.039);
            color=vec4(mist,.53)*a*(kind==vent ? .45 : .32);
        } else {
            float ember=kind==plume ? pow(1.-firePoint.z,3.) : 0.;
            vec3 ash=mix(vec3(.081,.055,.064),vec3(.38,.32,.30),cloud);
            color=vec4(ash+vec3(1.5,.29,.033)*ember,1.)*a*.84;
        }
        return;
    } else if (kind==lava) {
        // Keep the molten crust continuous across the floor and the falling sheets.
        float slope=1.-smoothstep(.38,.85,alpha);
        vec2 sheet=vec2(dot(firePoint.xz,vec2(.81,.59))*.084,firePoint.y*.029);
        vec2 st=mix(firePoint.xz*.044,sheet,slope);
        vec2 delta=texture(detailMap,st*.54+vec2(.013,.018)*t).rg-.5;
        float flow=texture(imageMap,st+delta*.32+vec2(.009,.027+.11*slope)*t).r;
        float vein=texture(detailMap,st*1.83+delta*.4+vec2(.013,.06+.23*slope)*t).r;
        float heatBand=exp(-abs(flow-.49)*12.);
        float crust=smoothstep(.42,.79,vein+.24*flow);
        vec3 pool=mix(vec3(.31,.039,.012),vec3(1.12,.45,.042),crust)+vec3(.36,.18,.02)*heatBand;
        vec3 falls=mix(vec3(.36,.021,.004),vec3(1.4,.5,.019),smoothstep(.08,.81,vein+.32*flow));
        float coverage=mix(.44,.62,slope);
        color=vec4(mix(pool,falls,slope),1.)*coverage*visibility;
        return;
    } else if (kind==ejecta || kind==spatter || kind==cinder) {
        float core=exp(-13.*r*r);
        float grain=kind==cinder ? 1. : texture(imageMap,uv).r;
        if (kind==ejecta) grain*=.5+texture(detailMap,uv).g;
        light=(core*2.3+.55*grain)*(1.-smoothstep(.32,1.,r));
        hue=mix(vec3(1.,.089,.005),vec3(1.,.79,.19),core);
    } else if (kind==flame || kind==tailFire) {
        vec2 shift=texture(detailMap,uv+firePoint.xy-vec2(.04,.88)*t).rg-.5;
        float noise=texture(imageMap,uv*.84+.08+shift*.16).r;
        float fire=(1.-smoothstep(.08,1.,length(q+shift*.46)))*(.29+.9*noise);
        fire+=.54*exp(-q.x*q.x*5.-q.y*q.y*2.4)*(1.-firePoint.z);
        float a=fire*alpha*visibility;
        color=vec4(mix(vec3(1.,.042,.002),vec3(1.8,.91,.12),fire*(1.-firePoint.z)),.82)*a;
        return;
    } else if (kind==wind || kind==gust || kind==rotor) {
        float taper=sin(uv.y*tau*.5);
        float streak=exp(-q.x*q.x*(kind==gust ? 4. : 6.));
        float grain=texture(imageMap,uv).r;
        float drift=kind==wind ? texture(detailMap,uv).r : grain;
        light=taper*taper*streak*(.52+.38*grain+.26*drift)*(kind==gust ? .72 : kind==wind ? .32 : .21);
        hue=mix(hue,vec3(.58,.85,1.),.54);
        opacity=.46;
    } else if (kind==windShell || kind==cannonShield) {
        bool shell=kind==windShell;
        vec2 st=uv*(shell ? vec2(5.,3.) : vec2(3.,1.5));
        vec2 warp=texture(imageMap,st+vec2(.027,-.055)*t).rg-.5;
        float flow=texture(imageMap,st*1.6+warp*.31-vec2(.04,.071)*t).r;
        float rim=pow(clamp(alpha,0.,1.),3.);
        float wave=.5+.5*cos(tau*(st.y+.23*warp.x+.08*sin(st.x*3.+t)-.17*t));
        float filament=pow(wave,18.)*(.32+.68*flow);
        float ripple=pow(.5+.5*cos(tau*(st.x*.6+st.y*1.7+.24*warp.y+.28*t)),9.);
        vec3 lut=texture(detailMap,vec2(clamp(.16+.46*flow+.36*rim,0.,1.),.5)).rgb;
        vec3 base=shell ? vec3(.64,.002,.135) : vec3(.93,.03,.33);
        vec3 pink=mix(base,lut,.13)+rim*vec3(.51,.11,.31);
        float power=.068+.13*flow+.61*rim+.25*filament+.12*ripple*flow;
        color=vec4(pink*power,.74*power)*visibility;
        return;
    } else if (kind==cannonLens) {
        light=(1.7*exp(-r*r*14.)+.66*texture(imageMap,uv).r)*(1.-smoothstep(.5,1.,r));
    } else if (kind==standby) {
        // The tower light emitter has no sprite. Approximate its
        // spill on the central column with narrow, depth-tested bands.
        float seam=pow(.5+.5*cos(uv.x*tau*12.),8.);
        float travel=.5+.5*sin(uv.y*21.-1.85*t);
        float ends=smoothstep(0.,.035,uv.y)*(1.-smoothstep(.96,1.,uv.y));
        light=ends*(.042+.17*seam)*(.87+.26*travel);
        opacity=.12;
    } else if (kind==pad || kind==shaft) {
        vec2 warp=texture(imageMap,uv*vec2(3.,1.)-vec2(.025,.1)*t).rg-.5;
        float field=texture(detailMap,uv*vec2(4.,1.)+warp*.09-vec2(.03,.16)*t).r;
        float edge=exp(-uv.y*5.);
        float lines=pow(.5+.5*sin(uv.x*36.*tau+.6*warp.x),16.);
        light=(.08+.33*field+lines*.18)*(.24+edge)*(1.-smoothstep(.24,1.,uv.y));
        if (kind==shaft) light+=.055*lines*sin(uv.y*tau*.5);
        opacity=.35;
    } else if (kind==barrier || kind==traces || kind==scan) {
        float v=uv.y;
        float edge=min(fract(uv.x),1.-fract(uv.x));
        float rim=exp(-edge*121.)+exp(-min(v,1.-v)*84.);
        float ripple=texture(detailMap,vec2(uv.x,v-.054*t)).r;
        vec2 coord=vec2(uv.x*1.5,v)+.017*ripple;
        float field=texture(imageMap,coord+vec2(.038*t,-.04*t)).r;
        if (kind==barrier) {
            hue=vec3(.004,.24,1.);
            light=.29+.21*field+.19*ripple+.23*(1.-v);
            opacity=.63;
        } else if (kind==traces) {
            float wave=.45+.07*sin(uv.x*7.+t*.61)+.03*sin(uv.x*18.-t*.32);
            float bars=smoothstep(.24,.81,.5+.5*cos(uv.x*tau*97.));
            float line=1.-smoothstep(.015,.019+.044*field,abs(v-wave));
            hue=vec3(.016,.69,1.);
            light=(.48*line+.084*field)*bars+.16*ripple*field;
        } else {
            hue=vec3(.048,.72,1.);
            light=.64*rim+.047*field*pow(.5+.5*cos(v*201.-time),6.);
        }
    } else if (kind==haze || kind==blight) {
        vec2 flow=texture(detailMap,uv*.8+vec2(.057,-.081)*t).rg-.5;
        float smoke=texture(imageMap,uv+.24*flow-vec2(0.,.094*t)).r;
        float weight=alpha*visibility*(1.-smoothstep(.17,.98,r))*(.19+.81*smoke);
        vec3 plum=mix(vec3(.012,.002,.023),vec3(.24,.002,.06),smoke*smoke);
        color=kind==haze ? vec4(plum*weight,weight*.76) : vec4(vec3(.81,.007,.084)*weight,.21*weight);
        return;
    } else if (kind==vortex || kind==veil) {
        vec2 wind=vec2(uv.x*5.-t*.042,uv.y*.75+t*.023);
        vec2 flow=texture(detailMap,wind).rg-.5;
        vec4 noise=texture(imageMap,wind*vec2(.83,1.37)+flow*.27);
        float axis=q.y+.46*flow.x+.24*sin(wind.x*4.);
        float band=(1.-smoothstep(.24,1.,abs(q.y)))*alpha*visibility;
        float filament=exp(-abs(axis)*22.)+exp(-abs(axis+.29+flow.y*.23)*49.)*.63;
        float mist=band*(.48+.52*noise.r);
        float streak=band*filament*(.35+.65*noise.g);
        float hot=pow(.5+.5*sin(wind.x*21.+axis*6.+t),4.);
        vec3 crimson=hue*streak*(.91+.83*hot)+vec3(.071,.001,.038)*mist;
        color=vec4(crimson,min(.87,.84*mist+.12*streak))*(kind==veil ? .59 : 1.);
        return;
    } else if (kind==consoleRing || kind==consoleGlow || kind==stream || kind==warp) {
        float pulse=.84+.16*sin(t*2.6);
        float tex=texture(imageMap,uv).r;
        if (kind==warp) {
            vec2 shift=texture(detailMap,uv*vec2(4.,1.)-vec2(.07,.16)*t).rg-.5;
            float ripple=texture(imageMap,uv+shift*.1).r;
            light=(.22+.31*ripple)*exp(-uv.y*3.)*pulse;
        } else {
            float core=exp(-r*r*7.);
            if (kind==consoleRing) light=exp(-abs(r-.86)*37.)*(1.1+.6*tex);
            else light=(.48*tex+.67*core)*pulse*(1.-smoothstep(.4,1.,r));
            hue=mix(hue,vec3(.38,.84,1.),core);
        }
    } else if (kind==corruption) {
        vec2 flow=texture(detailMap,uv*vec2(5.,1.)-vec2(.071,.12)*t).rg-.5;
        float fog=texture(imageMap,uv*vec2(4.,1.)+.32*flow).r;
        float w=visibility*(1.-smoothstep(.27,1.,abs(q.y)))*(.25+.72*fog);
        color=vec4(vec3(.14,.001,.028)+vec3(.69,.013,.116)*exp(-abs(q.y+flow.y*.72)*23.),.74)*w;
        return;
    } else if (kind==beam) {
        float band=abs(q.y);
        float filament=texture(imageMap,vec2(uv.x*64.-t,uv.y)).r;
        float flicker=texture(detailMap,uv*vec2(37.,1.)-vec2(t*.61,0.)).r;
        float focus=exp(-band*21.);
        hue=mix(vec3(1.,.009,.015),vec3(1.,.61,.36),focus);
        light=(focus*2.45+exp(-band*4.2)*(.49+.15*filament+.11*flicker))*(1.-smoothstep(.97,1.,uv.x));
    } else if (kind==halo || kind==emitterGlow || kind==alarm) {
        float glow=texture(imageMap,uv).r;
        if (kind==halo) light=exp(-abs(r-.72)*32.)*(.57+glow);
        else {
            float core=exp(-r*r*14.);
            light=(.45*glow+1.61*core)*(1.-smoothstep(.43,1.,r));
            hue=mix(hue,vec3(1.,.48,.26),core);
        }
    } else if (kind==fountain || kind==jet || kind==cascade || kind==spray || kind==splash || kind==wake) {
        bool mist=kind==spray || kind==splash;
        vec2 flow=mist ? uv : kind==wake ? vec2(uv.x*15.,uv.y) : uv*vec2(1.,3.)-vec2(0.,time*.88);
        vec2 warpUv=texture(detailMap,flow*.84+vec2(.04,.16)*t).rg-.5;
        float froth=texture(imageMap,flow+.13*warpUv).r;
        float mask=mist ? 1.-smoothstep(.16,1.,r) : kind==wake ? 1.-smoothstep(.15,1.,abs(q.y)) :
            (1.-smoothstep(.44,1.,abs(q.x+.21*warpUv.x)))*(1.-smoothstep(.72,1.,uv.y));
        if (kind==fountain) froth=mix(froth,1.,.36*(1.-uv.y));
        float a=visibility*alpha*mask*(.18+.55*froth)*(mist ? .56 : .78);
        vec3 water=mix(vec3(.21,.49,.69),vec3(.91,1.,1.),clamp(froth+.24*warpUv.y+(mist ? .32 : 0.),0.,1.));
        color=vec4(water*a,a);
        return;
    } else if (kind==seal) {
        vec2 flow=texture(detailMap,uv-vec2(0.,.047*t)).rg-.5;
        vec4 mask=texture(imageMap,uv+.025*flow);
        light=mask.a*mask.r*(.31+.12*sin(uv.y*25.-t))*(1.-smoothstep(.78,1.,max(abs(q.x),abs(q.y))));
        opacity=.25;
    } else {
        vec4 tex=texture(imageMap,uv);
        float mask=tex.r*tex.a;
        if (kind==rays) {
            light=mask*(1.-abs(q.x))*(1.-abs(q.y))*.22;
        } else if (kind==flare) {
            light=(.7*mask+.28*exp(-q.y*q.y*32.))*(1.-abs(q.x))*(1.-abs(q.y));
        } else if (kind==iris || kind==corona) {
            float core=exp(-r*r*8.);
            hue=mix(vec3(.018,.33,1.),vec3(.41,.92,1.),core);
            light=(kind==iris ? 2.1*core+.61*mask : .33*mask+.2*core)*(1.-smoothstep(.57,1.,r));
        } else {
            float core=exp(-18.*r*r);
            light=1.66*(mask+.39*core)*(1.-smoothstep(.68,1.,r));
            hue=kind==ember ? mix(vec3(.97,.002,.095),vec3(1.,.23,.34),core) : mix(hue,vec3(.58,.91,1.),core);
        }
    }
    float energy=light*visibility*alpha;
    color=vec4(hue*energy,min(.7,energy*opacity));
}
