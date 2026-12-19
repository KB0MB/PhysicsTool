#version 330 core
in vec3 aPosition, aNormal;
in vec2 aAlbedoUv, aSpmUv, aNormalUv, aAmbientOcclusionUv, aAuxiliaryUv;
in vec4 aTangent;
uniform mat4 uMvp;
out vec3 vNormal;
out vec3 surfacePosition;
out vec2 vAlbedoUv, vSpmUv, vNormalUv, vAmbientOcclusionUv;
flat out ivec3 slots;
void main()
{
    gl_Position=uMvp*vec4(aPosition,1);
    vNormal=aNormal;
    surfacePosition=aPosition;
    vAlbedoUv=aAlbedoUv; vSpmUv=aSpmUv; vNormalUv=aNormalUv; vAmbientOcclusionUv=aAmbientOcclusionUv;
    slots=ivec3(aAuxiliaryUv,aTangent.x);
}
