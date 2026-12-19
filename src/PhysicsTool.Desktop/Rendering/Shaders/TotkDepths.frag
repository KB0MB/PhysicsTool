#version 330 core
in vec2 clip;
out vec4 color;
uniform mat4 inverseCamera;
uniform sampler2D sceneColor, sceneDepth;
uniform int rootCount;
uniform vec3 rootOffset[8];
uniform int markCount;
uniform vec3 markOffset[8];
uniform int lampCount;
uniform vec3 lampOffset[8], lampTint[8];
uniform int panelCount;
uniform vec3 panelOffset[4];
uniform int lavaCount;
uniform float lavaTime, lavaFade[12];
uniform vec3 lavaCenter[12], lavaExtent[12];

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    vec3 inputColor = texelFetch(sceneColor, pixel, 0).rgb;
    float depth = texelFetch(sceneDepth, pixel, 0).r;
    vec4 view = inverseCamera * vec4(clip, depth * 2.0 - 1.0, 1.0);
    vec3 ray = normalize(view.xyz);
    float metres = length(view.xyz) / max(view.w, 0.00001);

    // Fade to a cool subterranean haze near the horizon, not a daylight sky.
    float horizon = exp(-5.0 * abs(ray.y + 0.08));
    vec3 mist = mix(vec3(0.024,0.030,0.064), vec3(0.082,0.185,0.211), horizon);
    mist += vec3(0.015,0.023,0.025) * max(-ray.y, 0.0);

    // Preserve saturated glow and selection colours against the dim rock.
    float peak = max(inputColor.r, max(inputColor.g, inputColor.b));
    float bright = smoothstep(0.47, 0.92, peak);
    vec3 shaded = inputColor * vec3(0.66,0.82,0.91) + vec3(0.010,0.018,0.029);
    shaded = mix(shaded, inputColor, bright);
    float visibility = exp(-max(metres - 10.0, 0.0) * mix(0.0047,0.0024,bright));
    vec3 scatter = vec3(0.0);
    if (rootCount > 0 || markCount > 0 || lampCount > 0 || lavaCount > 0 || panelCount > 0) {
        vec3 position = ray * metres;
        vec3 face = cross(dFdx(position),dFdy(position));
        face *= inversesqrt(max(dot(face,face),1.e-14));
        // The luminous ceiling spans the ring. Confine bounce to the room
        // below the panel and integrate haze only up to visible surfaces.
        for (int i = 0; i < panelCount; ++i) {
            vec3 delta = panelOffset[i]-position;
            float radius = length(delta.xz);
            float room = smoothstep(0.,3.,delta.y)*(1.-smoothstep(27.,30.,delta.y))
                *(1.-smoothstep(24.,32.,radius));
            float incidence = clamp(dot(face,normalize(delta+vec3(0.,8.,0.))),0.,1.);
            float center = 1.-smoothstep(2.,24.,radius);
            vec3 ceiling = vec3(1.,.89,.64)*(.13+.29*center)*(.2+.8*incidence);
            vec3 ring = vec3(.04,.23,.19)*smoothstep(19.,25.,radius);
            shaded += (ceiling+ring)*(.26+inputColor)*room*(1.-bright);
            vec3 axis = panelOffset[i]-vec3(0.,14.,0.);
            float t = clamp(dot(ray,axis),0.,metres);
            vec3 gap = axis-t*ray;
            float scatterWeight = exp(-dot(gap,gap)/160.)*smoothstep(0.,22.,t);
            scatter += vec3(.061,.056,.036)*scatterWeight*visibility;
        }
        if (lavaCount > 0) {
            // Bound the irradiance at joins between adjacent pool tiles.
            float bounce = 0., air = 0.;
            for (int i = 0; i < lavaCount; ++i) {
                vec3 delta = lavaCenter[i]-position;
                delta -= clamp(delta,-lavaExtent[i],lavaExtent[i]);
                float d2 = dot(delta,delta);
                if (d2 < 2025.) {
                    float incidence = max(0.,dot(face,delta)*inversesqrt(max(.1,d2)));
                    float edge = 1.-d2/2025.;
                    float light = lavaFade[i]*edge*edge/(1.+d2*.006);
                    bounce = max(bounce,light*(.32+.85*incidence));
                    air = max(air,light);
                }
            }
            float pulse = 1.+.046*sin(lavaTime*2.7)+.032*sin(lavaTime*5.1);
            shaded += vec3(1.,.38,.075)*(.17+inputColor)*bounce*pulse*(1.-bright);
            scatter += vec3(.067,.025,.005)*air*pulse*visibility*smoothstep(0.,16.,metres);
            // Only gather visible hot neighbours. This gives the rim of a dark
            // grate a glow without brightening everything behind the wall.
            if (air > .02) {
                ivec2 size = textureSize(sceneColor,0);
                vec2 tap = vec2(1.,0.);
                float glow = 0.;
                for (int j = 0; j < 8; ++j) {
                    ivec2 q = pixel + ivec2(round(tap*(2.+1.6*float(j))*float(size.y)/960.));
                    vec3 s = texelFetch(sceneColor,clamp(q,ivec2(0),size-1),0).rgb;
                    glow += smoothstep(.59,.93,s.r-s.b)*smoothstep(.18,.65,s.g);
                    tap = mat2(-.737,.676,-.676,-.737)*tap;
                }
                scatter += vec3(.030,.013,.002)*glow*sqrt(air)*visibility;
            }
        }
        for (int i = 0; i < rootCount; ++i) {
            vec3 origin = rootOffset[i];
            vec3 delta = origin - position;
            float d2 = dot(delta,delta);
            float falloff = max(0.0,1.0-d2/(95.0*95.0));
            float incidence = max(dot(face,delta)*inversesqrt(max(1.0,d2)),0.0);
            vec3 warm = vec3(1.0,.76,.42);
            shaded += warm * (.08+inputColor) * (1.0-bright) * (.18+incidence)
                * falloff*falloff / (1.0+d2/980.0);
            // Limit the halo to the unoccluded part of the view ray.
            float t = dot(origin,ray);
            vec3 radial = origin - ray*t;
            float fog = exp(-dot(radial,radial)/290.0) * smoothstep(-16.,16.,metres-t);
            scatter += .18*warm*fog*smoothstep(0.,18.,t)*exp(-.003*max(t,0.));
        }
        for (int i=0; i<markCount; ++i) {
            vec3 delta=markOffset[i]-position;
            float d2=dot(delta,delta);
            float reach=max(0.,1.-d2/30.);
            float fade=1.-smoothstep(60.,95.,length(markOffset[i]));
            float wrap=max(0.,dot(face,delta)*inversesqrt(max(.01,d2)));
            vec3 light=vec3(.035,.78,.39)*fade;
            shaded+=light*max(vec3(0.),1.-shaded)*(.22+.6*wrap)*reach*reach/(1.+d2*.4);
            float t=dot(markOffset[i],ray);
            vec3 radial=markOffset[i]-ray*t;
            scatter+=light*.15*exp(-dot(radial,radial)*1.6)*smoothstep(-.2,.6,metres-t)*smoothstep(.2,1.6,t);
        }
        for (int i = 0; i < lampCount; ++i) {
            vec3 delta = lampOffset[i]-position;
            float d2 = dot(delta,delta);
            if (d2 < 144.) {
                float incidence = max(0.,dot(face,delta)*inversesqrt(max(.01,d2)));
                float falloff = 1.-d2/144.;
                vec3 light = lampTint[i]*(.065+inputColor)*(1.-bright)*(.14+incidence)
                    *falloff*falloff/(1.+d2*.12);
                shaded += light*max(vec3(0.),1.-shaded);
            }
        }
    }
    color = vec4(mix(mist, shaded, visibility) + scatter, 1.0);
}
