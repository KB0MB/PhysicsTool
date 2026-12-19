#version 330 core
in vec3 aPosition;
in vec3 aNormal;
in vec2 aAlbedoUv;
uniform vec3 eyePoint;
uniform mat4 camera,world;
uniform vec3 rightAxis,upAxis,offset,size;
uniform int kind,count;
uniform float time,phase,life;
out vec2 uv;
out float alpha;
out vec3 firePoint;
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

vec3 scatter(float seed) {
    vec3 p=fract(vec3(.1031,.11369,.13787)*seed);
    p+=dot(p,p.yzx+19.19);
    return fract((p.xxy+p.yzz)*p.zyx);
}

void main() {
    float id=float(gl_InstanceID);
    vec3 seed=scatter(phase*157.+id+3.);
    float age=fract(time*30./max(18.,life)+(id+.5)/float(count)+phase);
    float theta=tau*(seed.x+age*.081);
    vec2 radial=vec2(cos(theta),sin(theta));
    float edge=float(gl_VertexID&1), stepId=float(gl_VertexID>>1);
    uv=vec2(edge,stepId);
    vec2 q=uv*2.-1., billboard=vec2(0.);
    vec3 p=offset;
    alpha=1.;
    firePoint=vec3(0.);
    if (kind==ashFall) {
        float u=fract(time*(.042+.035*seed.y)+phase+(id+.5)/float(count));
        float angle=tau*(seed.z+.035*u);
        p.xz+=vec2(cos(angle),sin(angle))*101.*sqrt(seed.x)+vec2(32.,9.)*(u-.5);
        p.y-=154.*u;
        billboard=q*vec2(.12,.24)*(.45+seed.y);
        alpha=sin(u*3.14159);
        firePoint=vec3(seed.xy,u);
    } else if (kind==springSteam || kind==fume || kind==ashCloud) {
        float u=fract(time*clamp(30./max(life,1.),.03,.28)*(.72+.45*seed.z)+phase+(id+.5)/float(count));
        if (kind==springSteam) {
            float w=size.x;
            p.xz+=radial*size.z*sqrt(seed.x)*.78+vec2(.29,.13)*w*u*u;
            p.y+=w*(.026+u*(.12+.26*seed.y));
            billboard=q*size.xy*vec2(.32,.175)*(.51+.82*u+.23*seed.z);
        } else if (kind==fume) {
            p.x+=(2.*seed.x-1.)*size.x*.48+size.y*u*u*.61;
            p.y+=size.z*.39+size.y*(.15+u*(1.48+.91*seed.y));
            p.z+=size.y*(.2+.46*seed.z+.48*u);
            billboard=q*size.y*(.55+.78*u+.36*seed.z);
        } else {
            p.xz+=radial*(71.+u*171.)+vec2(82.,22.)*u;
            p.y+=u*115.-63.+74.*seed.y;
            billboard=q*size.xy*(.47+.37*u);
        }
        float depth=length(eyePoint-(world*vec4(p,1.)).xyz);
        alpha=smoothstep(0.,.19,u)*(1.-smoothstep(.53,1.,u))*
            smoothstep(.07,.93,depth/max(.01,abs(billboard.x)*length(world[0].xyz)));
        firePoint=vec3(seed.xy,u);
    } else if (kind==moltenBurst || kind==poolBurst || kind==basinGlow) {
        // Pool droplets share their timing and origin with an expanding surface ring.
        bool pool=kind!=moltenBurst;
        float group=kind==basinGlow ? id : floor(id/4.);
        vec3 cluster=scatter(phase*169.+group+1.);
        float u=fract(time*(.21+.12*cluster.z)+cluster.x+phase);
        float h=pool ? .7+1.6*cluster.z : size.y;
        if (pool) p.xz+=(cluster.xy-.5)*11.;
        else {
            p.x+=(cluster.x*2.-1.)*size.x*.42;
            p.y+=size.z*.41;
            p.z+=size.y*(.26+.74*cluster.z);
        }
        if (kind==basinGlow) {
            p.y+=.065;
            p.xz+=q*(.41+u*h*1.8);
        } else {
            u=clamp((u-.08*seed.y)*(pool ? 2.6 : 1.74),0.,1.);
            p.xz+=radial*h*(.14+u*.86);
            p.y+=h*4.*u*(1.-u)*(.27+.82*seed.x);
            billboard=q*vec2(.083,.134)*(.7+.78*seed.z)*sqrt(h);
        }
        alpha=max(0.,sin(u*3.14159));
        firePoint=vec3(seed.xy,u);
    } else if (kind==updraftAsh) {
        float u=age;
        p.xz+=radial*(.57+2.8*u)*sqrt(seed.x)+vec2(3.1,.46)*u*u;
        p.y+=u*(11.+13.*seed.y);
        billboard=q*size.xy*(.59+.73*seed.z);
        alpha=sin(u*3.14159);
        firePoint=vec3(seed.xy,u);
    } else if (kind>=fallCrest && kind<=fallDrop) {
        bool rim=size.z<0.;
        float span=abs(size.z);
        if (rim) p.y+=.24;
        float h=size.x;
        float speed=clamp(30./max(life,1.),.57,1.12)*clamp(sqrt(8./max(h,1.)),.82,1.4);
        float u=fract(time*speed+seed.z);
        firePoint=seed;
        if (kind==fallFoam) {
            u=fract(time*.31+phase+id/float(count));
            if (rim) p.xz+=q*(span*1.42+.45*h*u);
            else p.xz+=q*vec2(span+.58*h,h*.81)*(.47+.69*u);
            p.y+=.025+.009*h;
            if (!rim) p.z+=h*u*.32;
            alpha=sin(u*3.14159);
            firePoint.z=u;
        } else {
            if (rim) {
                float side=4.*(id+.2+.6*seed.x)/float(count);
                float angle=floor(side)*tau*.25;
                vec2 outward=vec2(cos(angle),sin(angle));
                p.xz+=span*(outward+vec2(-outward.y,outward.x)*(2.*fract(side)-1.));
            } else {
                p.x+=(seed.x*2.-1.)*span;
                p.z+=(seed.y-.5)*.22*h;
            }
            if (kind==fallDrop || kind==fallSplash) {
                float arch=4.*u*(1.-u);
                float reach=kind==fallDrop ? .47 : .32;
                p.xz+=vec2(radial.x,.48+radial.y*.55)*h*u*reach;
                p.y+=h*(arch*(.08+reach*.71*seed.y)-.04);
                billboard=q*(kind==fallDrop ? vec2(.009,.019) : vec2(.24,.19))*
                    h*(.66+seed.z*.5)*(.85+u*.35);
            } else if (kind==fallCrest) {
                p.y+=h*(.16-.36*u*u);
                p.z+=h*(.23*u-.1);
                billboard=q*size.xy*vec2(.39,.26)*(.7+.4*seed.y);
            } else {
                u=fract(time*(.13+.08*seed.x)+seed.z);
                p.y+=h*(.04+u*(.36+.21*seed.y));
                p.xz+=h*u*vec2(.27*radial.x,.28+.16*radial.y);
                billboard=q*size.xy*(.26+.32*u);
            }
            float dist=length((world*vec4(p,1.)).xyz-eyePoint);
            alpha=sin(u*3.14159)*smoothstep(.04,.45,dist/max(.01,h*length(world[0].xyz)));
        }
    } else if (kind==sandWall || kind==footDust || kind==sandGust) {
        bool wall=kind==sandWall;
        float u=fract(time*(wall ? .044 : kind==footDust ? .31 : .17)+seed.y);
        float angle=tau*(id/float(count)+time*(wall ? .009 : .045)+.03*seed.z);
        vec2 dir=vec2(cos(angle),sin(angle));
        if (wall) {
            p.xz+=dir*size.x*(.83+.42*seed.x);
            p.y+=size.y*(.01+.24*u+.11*seed.z);
            billboard=q*size.xy*vec2(.55,.43)*(.76+.39*seed.x);
            alpha=smoothstep(12.,146.,length((world*vec4(p,1.)).xyz-eyePoint));
        } else if (kind==footDust) {
            p.xz+=dir*(7.+12.*u);
            p.y+=7.*u-4.;
            billboard=q*size.xy*vec2(.8,.48)*(.6+.65*u);
        } else {
            p.xz+=dir*size.x*(.34+seed.z*.88);
            p.y+=1.+19.*seed.x;
            p.xz+=vec2(-dir.y,dir.x)*q.x*(13.+39.*seed.z);
            p.y+=q.y*(.5+2.*seed.x);
        }
        alpha*=sin(u*3.14159);
        firePoint=seed;
    } else if (kind==weakFoot) {
        float a=tau*stepId/48.;
        uv=vec2(stepId/48.,edge);
        p=vec3(cos(a)*7.85,1.+10.*edge,sin(a)*7.85);
    } else if (kind==beamos) {
        uv=vec2(stepId/48.,edge);
        p.z+=size.y*uv.x;
        p.xy+=vec2(1.-id,id)*q.x*size.x;
    } else if (kind==generator) {
        billboard=q*size.xy*.25;
        alpha=.88+.12*sin(tau*(.62*time+phase));
    } else if ((kind>=arc && kind<=lockOn) || kind==ion || kind==impact || kind==hotSand) {
        // Charge, lock-on, then one short branched discharge. All layers share the same clock.
        float cycle=mod(time+5.85,7.5);
        float power=smoothstep(3.8,5.92,cycle)*(1.-smoothstep(6.06,6.83,cycle));
        float hit=smoothstep(5.79,5.87,cycle)*(1.-smoothstep(6.02,6.45,cycle));
        if (kind==impact) {
            p.y+=2.6;
            billboard=q*size.xy*vec2(.84,.48);
            alpha=hit;
        } else if (kind==hotSand) {
            float u=clamp((cycle-5.8)*(.68+seed.z),0.,1.);
            p.xz+=radial*u*(6.+15.*seed.y);
            p.y+=u*(1.-u)*(13.+44.*seed.z);
            billboard=q*size.xy*vec2(.64,1.65);
            alpha=sin(3.14159*u);
        } else if (kind==electrode) {
            p=offset*id;
            billboard=q*size.xy*(.32+.79*power);
            alpha=.43+1.19*power;
        } else if (kind==lockOn) {
            p.xz+=q*size.x*(5.5-2.2*power);
            alpha=power;
        } else {
            float u=stepId/48.;
            float tick=floor(time*13.)+phase*127.;
            float w=sin(u*3.14159);
            uv=vec2(u,edge);
            float width;
            if (kind==strike) {
                float split=.21+seed.z*.53;
                float branch=id==0. ? 0. : smoothstep(split,1.,u);
                vec3 path=(scatter(tick*17.+stepId)-.5)*7.+(scatter(tick+floor(stepId*.25))-.5)*12.;
                path-=normalize(offset-size)*dot(path,normalize(offset-size));
                p=mix(size,offset,u)+path*w+vec3(seed.x-.5,0.,seed.y-.5)*branch*64.;
                width=id==0. ? 5. : 1.45*branch;
                alpha=hit*(id==0. ? 1. : .66);
            } else if (kind==arc) {
                p=u*offset+vec3(0.,w*(4.+power*12.),0.);
                p+=(scatter(tick+id*71.+stepId)-.5)*w*(3.+power*5.);
                width=1.1+power*1.3;
                alpha=(.27+.66*power)*(.52+.48*seed.z);
            } else {
                float a=tau*(id/float(count)+.15*time+u*.25);
                p=vec3(cos(a),3.5*u-1.75,sin(a));
                p+=(scatter(tick+stepId+id*13.)-.5)*.42;
                width=.105;
                alpha=w*(.46+.54*seed.z);
            }
            vec3 axis=kind==strike ? offset-size : kind==arc ? offset : vec3(0.,1.,0.);
            vec3 side=cross(mat3(world)*axis,eyePoint-(world*vec4(p,1.)).xyz);
            side/=max(.001,length(side));
            billboard=vec2(dot(rightAxis,side),dot(upAxis,side))*q.x*width;
        }
    } else if (kind==lava) {
        firePoint=aPosition;
        alpha=abs(aNormal.y);
        uv=aAlbedoUv;
        gl_Position=camera*vec4(aPosition,1.);
        gl_Position.z-=.000002*gl_Position.w;
        return;
    } else if (kind==searchCone || kind==searchLens) {
        float sweep=phase*tau+time*.76;
        vec2 tilt=vec2(sin(sweep),cos(sweep*.72))*(size.z>.5 ? .26 : .105);
        p.y-=.36;
        if (kind==searchLens) billboard=q*.72;
        else {
            uv=vec2(stepId/48.,edge);
            vec2 dir=vec2(cos(uv.x*tau),sin(uv.x*tau));
            p.xz+=dir*mix(.19,size.x,edge)+tilt*size.y*edge;
            p.y-=size.y*edge;
            firePoint=vec3(tilt,0.);
            alpha=1.-abs(dot(normalize(mat3(world)*vec3(dir.x,size.x/size.y,dir.y)),
                normalize(eyePoint-(world*vec4(p,1.)).xyz)));
        }
    } else if (kind==plume || kind==smoke) {
        float u=fract(time*(.049+.014*seed.z)+phase+(id+.5)/float(count));
        float spread=kind==smoke ? 56.+134.*u : 23.+58.*u;
        p.xz+=radial*spread*sqrt(seed.y)+vec2(68.,19.)*u*u;
        p.y+=kind==smoke ? -121.+262.*u : 360.*u;
        billboard=q*size.xy*(.44+.33*u+.16*seed.z);
        alpha=smoothstep(0.,.21,u)*(1.-smoothstep(.62,1.,u));
        firePoint=vec3(seed.xy,u);
    } else if (kind==ejecta || kind==spatter) {
        bool high=kind==ejecta;
        float u=fract(time*(high ? .17 : .49)+seed.y);
        float h=high ? 42.+126.*seed.z : 1.5+6.*seed.z;
        float radius=high ? 19.+u*(55.+124.*seed.z) : 50.+134.*sqrt(seed.z)+u*6.;
        p=vec3(radial.x*radius,(high ? 1. : -1.)+h*4.*u*(1.-u),radial.y*radius);
        billboard=q*(high ? 1.5+2.5*seed.z : .31+.52*seed.y);
        alpha=sin(u*tau*.5);
    } else if (kind==heat || kind==cinder || kind==vent) {
        bool crater=count>100;
        float u=fract(time*(kind==vent ? .28 : .115)+phase+(id+.5)/float(count));
        float radius=kind==vent ? .45+u*2. : crater ? 41.+121.*seed.z : 36.*seed.z;
        p.xz+=radial*radius+vec2(1.,.45)*u*u*4.;
        p.y+=u*(kind==heat ? 8. : crater ? 49. : 19.);
        billboard=q*(kind==heat ? size.xy*vec2(.48,.145) :
            kind==vent ? size.xy*vec2(.75,.41) : vec2(.065,.11)*(1.+seed.z)*(crater ? 2.2 : 1.5));
        alpha=sin(tau*.5*u);
        firePoint=seed;
    } else if (kind==flame || kind==tailFire) {
        float u=fract(time*(kind==flame ? 1.03 : .48)+phase+(id+.5)/float(count));
        float scale=kind==flame ? 1. : 6.;
        vec3 base=(world*vec4(0.,0.,0.,1.)).xyz;
        p.xz=radial*(.22+.18*u)*scale;
        p.y=(.34+u*4.2)*scale;
        billboard=q*vec2(.77,1.48)*(1.-.44*u)*scale;
        alpha=(1.-smoothstep(.52,1.,u));
        firePoint=vec3(seed.xy,u);
        if(kind==tailFire) {
            gl_Position=camera*vec4(base+(p+billboard.x*rightAxis+billboard.y*upAxis)*length(world[0].xyz),1.);
            return;
        }
    } else if (kind==windShell) {
        gl_Position=camera*vec4(aPosition,1.);
        uv=aAlbedoUv;
        alpha=1.-abs(dot(normalize(aNormal),normalize(eyePoint-aPosition)));
        return;
    } else if (kind==cannonShield) {
        uv=vec2(stepId/48.,(id+edge)/float(count));
        float a=uv.x*tau, b=(uv.y-.5)*tau*.5;
        vec3 n=vec3(cos(a)*cos(b),sin(b),sin(a)*cos(b));
        p+=vec3(0.,9.5,0.)+n*vec3(12.2,12.5,12.2);
        alpha=1.-abs(dot(normalize(mat3(world)*n),normalize(eyePoint-(world*vec4(p,1.)).xyz)));
    } else if (kind==cannonLens) {
        p.y+=19.15;
        billboard=q*size.xy*1.9;
        alpha=.74+.24*sin(time*4.+phase*tau);
    } else if (kind==wind || kind==gust || kind==rotor) {
        float v=stepId/16.;
        uv=vec2(edge,v);
        bool wash=kind==rotor;
        float cycle=fract(phase+(id+.5)/float(count)+time*(wash ? .52 : .33+.22*seed.z));
        float u=cycle+(v-.5)*(wash ? .48 : kind==wind ? .61 : .24);
        float a=tau*seed.x + (wash ? -4.5 : 1.18)*u + .5*sin(2.4*u+seed.y*tau+time);
        vec2 dir=vec2(cos(a),sin(a));
        float radius=wash ? (9.+4.*seed.y)*(1.+.23*u) : (.18+.69*seed.y)*(.86+.2*u);
        float width=wash ? 1.02 : kind==wind ? .108*size.x : size.x*.56;
        p.xz+=dir*radius+vec2(-dir.y,dir.x)*q.x*width;
        p.y=wash ? -2.-u*18. : u;
        alpha=smoothstep(0.,.16,u)*(1.-smoothstep(.72,1.,u))*sin(cycle*tau*.5);
    } else if (kind==pad || kind==shaft || kind==standby) {
        uv=vec2(stepId/48.,edge);
        vec2 ring=vec2(cos(uv.x*tau),sin(uv.x*tau));
        if (kind==standby) {
            p.xz+=ring*2.38;
            p.y+=70.-(1.-edge)*size.y;
        } else {
            p.xz+=ring*size.x*(kind==pad ? .50 : .65);
            p.y+=edge*size.y;
        }
    } else if (kind==motes || kind==rays) {
        p.xz+=radial*1.27*sqrt(seed.z);
        p.y=.11+age*6.7;
        billboard=q*size.xy*(.28+.43*seed.y);
        alpha=sin(tau*.5*age);
    } else if (kind==barrier || kind==traces || kind==scan) {
        uv=vec2(stepId,edge);
        vec2 corner=vec2(stepId<1. || stepId>=3. ? -1. : 1.,stepId>=2. && stepId<4. ? -1. : 1.);
        // Fit the wall to the inner lip and soffit of the goal system.
        p.xz+=corner*size.xz*(2.78/2.4);
        p.y+=2.36+edge*size.y*(4.78/2.01);
    } else if (kind==barrierDust) {
        p+=vec3(cos(theta)*2.55,1.35+age*4.55,sin(theta)*2.55);
        billboard=q*size.xy;
        alpha=sin(tau*.5*age);
    } else if (kind==haze || kind==blight) {
        float u=fract(time*(kind==haze ? .115 : .28)+id/float(count)+phase);
        p.xz+=radial*size.x*(.05+.14*seed.y);
        p.y+=size.y*(u*.54+.21);
        billboard=q*size.xy*(.21+.17*u);
        alpha=sin(u*tau*.5);
    } else if (kind==ember) {
        float u=fract(time*(.21+.16*seed.y)+seed.x);
        float spread=size.x>.25 ? .38 : 1.;
        p.xz+=spread*radial*(.2+seed.z*3.+sin(u*4.+theta)*.5);
        p.y+=spread*(1.5+u*(3.+3.8*seed.y));
        billboard=q*size.xy*vec2(.285,.53)*(.45+seed.z)*spread;
        alpha=sin(u*tau*.5)*(.65+.35*cos(u*22.+theta));
    } else if (kind==vortex || kind==veil) {
        // Swept ribbons, with independent drift and a tapered curl at both ends.
        float u=stepId/96.;
        float bend=id*tau/float(count)+time*(kind==veil ? .045 : .102);
        float a=bend+u*(kind==veil ? 4.5 : 7.3)+.52*sin(id*3.71);
        float radius=size.x*(kind==veil ? .125-.054*u : .128-.106*u);
        radius+=17.*sin(a*2.+id)+9.*cos(u*19.+time*.3);
        float fade=sin(u*tau*.5);
        float width=fade*size.y*(kind==veil ? .041 : .021);
        p.xz+=vec2(cos(a),sin(a))*(radius+width*q.x*.36);
        p.y+=size.y*(u-.5)*(kind==veil ? .138 : .204)+37.*sin(a*1.44+id)+width*q.x;
        p.y-=kind==veil ? 59. : 40.;
        p.z-=kind==veil ? 57. : 0.;
        uv=vec2(u,edge);
        // A ribbon folds in projection as the camera passes its tangent.
        // Fade near the silhouette to avoid a hard, doubled edge.
        vec3 normal=normalize(mat3(world)*vec3(cos(a),-.36,sin(a)));
        float facing=abs(dot(normal,cross(rightAxis,upAxis)));
        alpha=fade*smoothstep(.04,.43,facing);
    } else if (kind==consoleRing || kind==consoleGlow || kind==stream) {
        bool padDust=kind==stream && offset.y>0.;
        if (!padDust) p+=vec3(0.,1.34,.29);
        if (kind==consoleRing) {
            p+=vec3(q.x,.57*q.y,-.82*q.y)*size.x*.51;
        } else if (kind==stream) {
            float u=fract(time*.44+phase+seed.x);
            p.xz+=radial*(padDust ? 2.32 : .32)*sqrt(seed.z);
            p.y+=u*(padDust ? 2.8 : .62);
            billboard=q*size.xy*.57;
            alpha=sin(u*tau*.5);
        } else billboard=q*size.xy*.7;
    } else if (kind==warp || kind==wake || kind==corruption) {
        float u=stepId/48.;
        float a=tau*u;
        vec2 dir=vec2(cos(a),sin(a));
        uv=vec2(u,edge);
        if (kind==warp) {
            p.xz+=dir*size.x*1.66;
            p.y+=.07+edge*size.y;
        } else if (kind==wake) {
            float w=fract(time*.115+id/3.);
            p.xz+=dir*(vec2(55.,87.)+w*17.+q.x*4.+2.*sin(a*7.+time));
            p.y+=.1;
            alpha=sin(w*tau*.5);
        } else {
            p.z-=4.9;
            p.xz+=dir*(4.25+.35*sin(a*4.+id+time)+q.x*.27);
            p.y+=.92+id*1.22+sin(a*2.+id+time*.57)*.86+q.x*.76;
        }
    } else if (kind==beam) {
        // Crossed light sheets along the authored Loc_Beam axis.
        uv=vec2(stepId/48.,edge);
        p.z+=uv.x*size.y;
        p.xy+=vec2(cos(id*tau/6.),sin(id*tau/6.))*q.x*size.x*.18;
    } else if (kind==halo) {
        float w=fract(time*.21+id/float(count));
        p.xy+=q*size.xy*(.22+.22*w);
        p.z+=w*66.;
        alpha=sin(w*tau*.5);
    } else if (kind==emitterGlow || kind==alarm) {
        billboard=q*size.xy*(kind==alarm ? .36 : 1.);
        alpha=.78+.22*sin(time*3.+phase*tau);
    } else if (kind==fountain || kind==cascade || kind==jet) {
        float u=stepId/48.;
        uv=vec2(edge,u);
        vec2 widthAxis=vec2(cos(id*tau/6.),sin(id*tau/6.));
        if (kind==fountain) {
            p.xz+=widthAxis*q.x*(4.3+17.*u*u);
            p.y+=u*103.;
        } else if (kind==jet) {
            p.x+=q.x*4.5*widthAxis.x;
            p.y+=u*36.-u*u*62.+q.x*4.5*widthAxis.y;
            p.z+=u*36.;
        } else {
            p.x+=q.x*size.x*.42;
            p.z+=1.9*u;
            p.y-=u*18.8;
        }
    } else if (kind==spray || kind==splash) {
        // Separate age from the azimuth seed so the plume fills every direction.
        float u=fract(time*(kind==spray ? .175 : .64)+phase+(id+.5)/float(count));
        if (kind==spray) {
            p.y+=(1.-u)*(59.+u*(165.+36.*seed.z));
            p.xz+=radial*(5.+u*(22.+26.*seed.y));
            billboard=q*vec2(2.+4.*seed.z,6.+9.*seed.z);
        } else {
            if (size.x>7.) p+=vec3(0.,-18.8,1.9);
            p.xz+=radial*u*size.x*.54;
            p.y+=u*(1.-u)*size.y*1.25;
            billboard=q*size.xy*.29;
        }
        alpha=sin(u*tau*.5);
    } else if (kind==seal) {
        p.xy+=q*size.xy;
    } else {
        float cycle=fract(time*.19+phase);
        float power=smoothstep(.45,.88,cycle)*(1.-smoothstep(.9,1.,cycle));
        alpha=.76+1.75*power;
        if (kind==charge) {
            float u=fract(cycle*3.+seed.x);
            p.xy+=radial*(1.-u)*(.34+.46*seed.z);
            p.z+=.1+sin(u*3.14)*seed.y*.37;
            billboard=q*size.xy*.093;
            alpha=power*sin(u*tau*.5);
        } else {
            billboard=q*size.xy*(kind==flare ? .083 : kind==iris ? .172 : .16)*(1.+.19*power);
        }
    }
    vec3 point=(world*vec4(p,1.)).xyz;
    point+=(billboard.x*rightAxis+billboard.y*upAxis)*length(world[0].xyz);
    gl_Position=camera*vec4(point,1.);
}
