#version 330 core
uniform sampler2D ribbons;
uniform bool storm, spray;
uniform float time;
in vec2 uv;
in float phase, distanceToEye;
out vec4 color;

void main() {
    float u = uv.x, t = uv.y;
    float clock = time/4096.;
    float travel = t*2.85;
    float a = texture(ribbons,vec2(.45*u+phase,travel-clock*2380.)).a;
    float b = texture(ribbons,vec2(.85*u-phase,travel*1.4-clock*2991.)).a;
    float lace = .65*a+.35*b;
    float foam = smoothstep(.31,.82,lace+.17*(1.-smoothstep(0.,.22,t)));
    float side = 1.-smoothstep(.56,1.,abs(u)+.44*(b-.5));
    float opacity = (.38+.59*foam)*side*(1.-smoothstep(.53,1.,t+.3*(.5-a)));
    if (spray) {
        opacity = .68*(1.-smoothstep(.01,.96,dot(uv,uv)));
        foam = 1.;
    }
    opacity *= 1.-smoothstep(storm ? 45. : 190.,storm ? 235. : 580.,distanceToEye);
    vec3 water = mix(vec3(.33,.74,.83),vec3(.94,1.,1.),foam);
    if (storm) water *= vec3(.74,.83,.91);
    color = vec4(water,opacity);
}
