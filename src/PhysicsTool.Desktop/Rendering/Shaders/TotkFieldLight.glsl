#ifndef PT_POOL
#ifdef GL_ES
layout(location=1) out vec4 groundBase;
layout(location=2) out vec4 groundNormal;
#else
out vec4 groundBase;
out vec4 groundNormal;
#endif

// Square-root encoding preserves dark rock colours in the two RGBA8 attachments.
void storeGround(vec3 base, vec3 n, float ao, float sun)
{
    groundBase = vec4(sqrt(max(base,vec3(0.0))),ao);
    groundNormal = vec4(n*.5+.5,sun);
}
#endif

#ifdef GL_ES
precision highp sampler2DArrayShadow;
#endif
uniform sampler2DArrayShadow ptSunDepth;
uniform mat4 ptSunCamera;
uniform int ptSunEnabled;

float fieldVisibility(vec3 position, vec3 geometricNormal, vec3 sun)
{
    if (ptSunEnabled == 0) return 1.0;
    vec3 n = dot(geometricNormal,sun) < 0.0 ? -geometricNormal : geometricNormal;
    vec3 p = (ptSunCamera * vec4(position + n*.072 + sun*.022,1.0)).xyz;
    float edge = max(max(abs(p.x),abs(p.y)),abs(p.z));
    if (edge >= 1.0) return 1.0;
    vec3 uvz = p*.5+.5;
    vec2 d = vec2(.75)/vec2(textureSize(ptSunDepth,0).xy);
    float lit = texture(ptSunDepth,vec4(uvz.xy+d,0.0,uvz.z))
              + texture(ptSunDepth,vec4(uvz.xy-d,0.0,uvz.z))
              + texture(ptSunDepth,vec4(uvz.xy+vec2(d.x,-d.y),0.0,uvz.z))
              + texture(ptSunDepth,vec4(uvz.xy+vec2(-d.x,d.y),0.0,uvz.z));
    return mix(lit*.25,1.0,smoothstep(.72,1.0,edge));
}

// Linear irradiance shared by the TotK field's ground, cave walls and placed models.
vec3 fieldDiffuse(vec3 n, vec3 sun, float ambientPower, float sunPower)
{
    float sky = clamp(0.5 + 0.5 * n.y, 0.0, 1.0);
    vec3 bounce = mix(vec3(.245,.222,.194), vec3(.54,.60,.67), sky);
    float daylight = max(dot(n, sun), 0.0);
    return ambientPower * bounce + sunPower * vec3(.59,.545,.47) * daylight;
}
