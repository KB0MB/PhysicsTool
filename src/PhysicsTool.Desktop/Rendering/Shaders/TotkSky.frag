#version 330 core
in vec2 clip;
out vec4 color;
uniform mat4 inverseCamera;
uniform vec3 sunDirection;
uniform float direct;
uniform bool islands, hasSun, hasClouds;
uniform bool windStorm;
uniform float stormTime;
uniform sampler2D sunImage, cloudPattern;

// Sample the two independent cloud fields at different orientations. The
// lower deck is seen from above; the surface sees shaded cloud bases instead.
vec3 clouds(vec3 sky, vec3 ray, float facing)
{
    bool deck = islands && ray.y < 0.0;
    float altitude = deck ? -ray.y : ray.y;
    vec2 plane = ray.xz / (max(altitude, 0.0) + 0.095);
    vec2 uv = plane * (deck ? vec2(0.37,0.32) : vec2(0.18,0.21)) + vec2(0.21,0.42);
    mat2 turn = mat2(0.8,0.6,-0.6,0.8);
    float mass = texture(cloudPattern, uv).a;
    float billows = texture(cloudPattern, turn * uv * 2.7).r;
    float detail = texture(cloudPattern, uv * 8.9).a;
    float density = dot(vec3(mass,billows,detail), vec3(0.56,0.30,0.14));
    float edge = deck ? 0.38 : (islands ? 0.61 : 0.54);
    float cover = smoothstep(edge - 0.06, edge + 0.095, density);
    float shade = texture(cloudPattern, uv + 0.043 * sunDirection.xz).a;
    float silver = clamp(0.5 + 1.6 * (mass - shade) + 0.42 * (billows - 0.5), 0.0, 1.0);
    vec3 base = deck ? vec3(0.68,0.79,0.93) : vec3(0.72,0.85,0.94);
    vec3 cloud = mix(base, vec3(1.0,0.99,0.94), silver + 0.2 * facing);
    float fade = smoothstep(0.01, deck ? 0.35 : 0.22, altitude);
    return mix(sky, cloud, cover * fade * (deck ? 0.97 : islands ? 0.42 : 0.83));
}

// Tile the storm wall an integer number of times around the horizon.
// Use explicit LOD at the azimuth wrap and a planar cloud deck at the poles.
vec3 storm(vec3 sky, vec3 ray, float facing)
{
    float height = abs(ray.y);
    float azimuth = height > .9999 ? 0. : atan(ray.z,ray.x)/6.2831853;
    float time = stormTime / 4096.;
    vec2 uv = vec2(azimuth*3. + .3*ray.y + time*51.,ray.y*1.85+.5);
    float mass = textureLod(cloudPattern,uv,1.).a;
    float wisps = textureLod(cloudPattern,2.*uv + vec2(time*39.,mass*.14),1.).r;
    float density = smoothstep(.06,.97,.68*mass+.32*wisps);
    vec3 shade = mix(vec3(.26,.36,.48),vec3(.74,.84,.90),density);
    shade += vec3(.19,.16,.12)*facing*density;
    shade = mix(shade,vec3(.64,.76,.86),.32*(1.-height));
    float eye = smoothstep(.23,.88,ray.y + .15*mass);
    return mix(sky,shade,(1.-eye)*(1.-smoothstep(.53,.94,height)));
}

void main()
{
    vec3 ray = normalize((inverseCamera * vec4(clip,0.5,1.0)).xyz);
    float height = max(ray.y, 0.0);
    vec3 horizon = islands ? vec3(0.93,0.95,0.96) : vec3(0.83,0.91,0.91);
    vec3 middle = islands ? vec3(0.32,0.70,0.91) : vec3(0.43,0.77,0.88);
    vec3 zenith = islands ? vec3(0.08,0.32,0.68) : vec3(0.15,0.49,0.77);
    vec3 sky = mix(horizon, middle, 1.0 - exp(-height * 7.0));
    sky = mix(sky, zenith, smoothstep(0.08,1.0,height));
    vec3 below = islands ? vec3(0.38,0.64,0.84) : vec3(0.49,0.67,0.72);
    sky = mix(sky, below, smoothstep(0.0,0.64,-ray.y));

    float facing = max(0.0, dot(ray, sunDirection));
    float strength = clamp(direct,0.0,1.0);
    if (hasClouds) sky = clouds(sky, ray, facing * facing * strength);
    if (hasClouds && windStorm) sky = storm(sky,ray,facing*facing*strength);

    // Chord distance is stable at the sun centre and independent of FOV.
    float d = length(ray - sunDirection);
    float glow = 0.28 * exp(-4.8*d) + 0.42 * exp(-21.0*d);
    sky = mix(sky, vec3(1.0,0.98,0.86), strength * glow);
    if (d < 0.065)
    {
        vec3 axis = abs(sunDirection.y) < 0.99 ? vec3(0,1,0) : vec3(1,0,0);
        vec3 right = normalize(cross(axis, sunDirection));
        vec3 up = cross(sunDirection, right);
        vec2 uv = vec2(dot(ray,right),dot(ray,up)) / 0.108 + 0.5;
        float disc = hasSun ? textureLod(sunImage, clamp(uv,0.01,0.99),0.0).a
                            : 1.0 - smoothstep(0.018,0.022,d);
        sky = mix(sky, vec3(1.0,1.0,0.96), strength * smoothstep(0.55,0.96,disc));
    }
    color = vec4(sky,1.0);
}
