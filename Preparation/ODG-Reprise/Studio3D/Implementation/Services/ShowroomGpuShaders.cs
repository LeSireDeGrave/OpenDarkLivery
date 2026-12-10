// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Services;

internal static class ShowroomGpuShaders
{
    internal const string Vertex = """
        layout(location=0) in vec3 position;
        layout(location=1) in vec3 normal;
        layout(location=2) in vec2 paintUv;
        layout(location=3) in vec2 baseUv;
        layout(location=4) in vec2 metalUv;
        layout(location=5) in vec2 normalUv;
        layout(location=6) in vec2 aoUv;
        layout(location=7) in vec2 emissionUv;
        layout(location=8) in vec3 corner;
        layout(location=9) in float island;
        layout(location=10) in float surface;
        layout(location=11) in vec2 coatUv;
        layout(location=12) in vec2 coatRoughnessUv;

        uniform mat4 rotation;
        uniform vec2 projectionScale;
        uniform vec2 pan;
        uniform float distanceToCamera;
        uniform float focusDepth;
        uniform vec2 opticalOffset;
        uniform vec2 cameraTranslation;
        uniform int orthographic;
        uniform vec4 tile;
        uniform int background;
        out vec3 viewPosition;
        out vec3 modelPosition;
        out vec3 vertexNormal;
        out vec2 paint;
        out vec2 base;
        out vec2 metal;
        out vec2 bump;
        out vec2 ao;
        out vec2 emission;
        out vec2 varnish;
        out vec2 varnishRoughness;
        out vec3 bary;
        flat out float islandId;
        flat out float surfaceId;

        void main() {
            if (background != 0) {
                vec2 p = vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0);
                base = ((p - tile.zw) / tile.xy + 1.0) * 0.5;
                gl_Position = vec4(p, 0.0, 1.0);
                return;
            }
            vec3 p = (rotation * vec4(position, 1.0)).xyz;
            float w = orthographic != 0 ? 1.0 : distanceToCamera + p.z;
            float scale = orthographic != 0 ? 1.0 / distanceToCamera : 1.0;
            vec2 shift = opticalOffset * ((distanceToCamera + p.z) / focusDepth - 1.0) - cameraTranslation;
            vec2 projected = (p.xy + shift) * projectionScale * scale + pan * w;
            float z = orthographic != 0 ? p.z / 16.0 : 1.001 * w - 0.10005;
            gl_Position = vec4(projected * tile.xy + tile.zw * w, z, w);
            viewPosition = p;
            modelPosition = position;
            vertexNormal = (rotation * vec4(normal, 0.0)).xyz;
            paint = paintUv; base = baseUv; metal = metalUv; bump = normalUv;
            ao = aoUv; emission = emissionUv; bary = corner; islandId = island; surfaceId = surface;
            varnish = coatUv; varnishRoughness = coatRoughnessUv;
        }
        """;

    internal const string Fragment = """
        in vec3 viewPosition;
        in vec3 modelPosition;
        in vec3 vertexNormal;
        in vec2 paint;
        in vec2 base;
        in vec2 metal;
        in vec2 bump;
        in vec2 ao;
        in vec2 emission;
        in vec2 varnish;
        in vec2 varnishRoughness;
        in vec3 bary;
        flat in float islandId;
        flat in float surfaceId;
        out vec4 outputColor;

        uniform int background, environment, mode, finishMode, painted, hasPaint, hasBase, alphaMode, unlit, proceduralCarbon;
        uniform int libreCorsa;
        uniform vec4 libreCorsaModelSpace;
        uniform int hasMetal, hasNormal, hasAo, hasEmission, hasOpacity, hasHdri, hasBackdrop, hasSelection, showHover;
        uniform int hasCoat, hasCoatRoughness;
        uniform int hasIslands;
        uniform int reflections, floorEnabled, shadowEnabled;
        uniform int scenery;
        uniform vec4 contactFootprint;
        uniform float contactGround;
        uniform vec4 baseColor, selectionBox;
        uniform vec3 emissionFactor;
        uniform float cutoff, metallic, roughness, normalStrength, aoStrength, coat, coatRoughness, exposure, lightAngle, hoverIsland, hoverSurface;
        uniform vec2 lights, backgroundAspect, lightDistances;
        uniform vec3 keyDirection, fillDirection, keyColor, fillColor, whiteGain;
        uniform mat4 rotation;
        uniform vec3 hdrSh[9];
        uniform float hdrMaxLod;
        uniform vec4 basePlacement, metalPlacement, normalPlacement, aoPlacement, emissionPlacement;
        uniform vec3 baseSampling, metalSampling, normalSampling, aoSampling, emissionSampling;
        uniform vec4 coatPlacement, coatRoughnessPlacement;
        uniform vec3 coatSampling, coatRoughnessSampling;
        uniform sampler2D paintTex, baseTex, metalTex, normalTex, aoTex, emissionTex, opacityTex, hdriTex, selectionTex, islandsTex;
        uniform sampler2D coatTex, coatRoughnessTex;
        uniform vec2 islandsSize;

        vec3 linearColor(vec3 color) {
            return mix(color / 12.92, pow((color + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), color));
        }
        vec3 displayColor(vec3 color) {
            color = clamp(color, 0.0, 1.0);
            return mix(color * 12.92, pow(color, vec3(1.0 / 2.4)) * 1.055 - 0.055, step(vec3(0.0031308), color));
        }
        float fourthPower(float x) { float square = x * x; return square * square; }
        vec4 libreCorsaPaint() {
            // The camera looks along +Z. This winding test matches the CPU rasterizer.
            vec3 normal = transpose(mat3(rotation)) * vertexNormal;
            bool hasNormalVector = dot(normal, normal) > 0.0;
            normal = hasNormalVector ? normalize(gl_FrontFacing ? -normal : normal) : vec3(0.0, 1.0, 0.0);
            vec3 point = modelPosition * libreCorsaModelSpace.w + libreCorsaModelSpace.xyz;
            vec3 weights = vec3(fourthPower(normal.x), fourthPower(normal.y < 0.0 ? normal.y * 0.3 : normal.y),
                fourthPower(normal.z) * abs(normal.z));
            if (point.y > 0.4 && point.z > 1.25 && normal.y > 0.42) weights.y *= 2.6;
            if (point.y > 0.85 && point.z < -1.94) {
                if (abs(point.x) >= 0.86) weights.x = max(weights.x, 4.0);
                else if (normal.z < -0.35) weights.z = max(weights.z, 3.5);
                else weights.y = max(weights.y, 3.5);
            }
            weights /= weights.x + weights.y + weights.z;
            vec3 box = clamp(vec3((point.x + 1.01) / 2.02, (1.16 - point.y) / 0.96, (point.z + 2.41) / 5.10), 0.0, 1.0);
            vec2 top = vec2(2.0 + 2044.0 * box.z, 2.0 + 828.0 * (1.0 - box.x));
            vec2 side = normal.x < 0.0 ? vec2(2.0 + 2044.0 * box.z, 1282.0 + 444.0 * box.y)
                : vec2(2.0 + 2044.0 * (1.0 - box.z), 834.0 + 444.0 * box.y);
            vec2 end = vec2(normal.z < 0.0 ? 2.0 + 1020.0 * (1.0 - box.x) : 1026.0 + 1020.0 * box.x,
                1730.0 + 316.0 * box.y);
            return weights.x * texture(paintTex, side / 2048.0) + weights.y * texture(paintTex, top / 2048.0)
                + weights.z * texture(paintTex, end / 2048.0);
        }
        float carbonWeave(vec2 p) {
            p *= 145.0;
            bool thread = mod(floor(p.x) - floor(p.y), 4.0) < 2.0;
            return (thread ? 1.0 : -1.0) * (0.55 + 0.45 * cos(6.283185 * (thread ? p.x : p.y)));
        }
        float wrapUv(float v, float modeValue) {
            if (modeValue == 33071.0) return clamp(v, 0.0, 1.0);
            if (modeValue == 33648.0) return 1.0 - abs(mod(v, 2.0) - 1.0);
            return fract(v);
        }
        vec2 place(vec2 at, vec4 placement, vec3 sampling) {
            float c = cos(sampling.x); float s = sin(sampling.x);
            at = mat2(c, s, -s, c) * (at * placement.zw) + placement.xy;
            return vec2(wrapUv(at.x, sampling.y), wrapUv(at.y, sampling.z));
        }
        vec3 rotatedLight(vec3 light) {
            float c = cos(lightAngle); float s = sin(lightAngle);
            return normalize(vec3(c * light.x + s * light.z, light.y, -s * light.x + c * light.z));
        }
        vec3 environmentDirection(vec3 direction) {
            vec3 world = transpose(mat3(rotation)) * direction;
            float c = cos(lightAngle); float s = sin(lightAngle);
            return vec3(c * world.x - s * world.z, world.y, s * world.x + c * world.z);
        }
        // Modified GLSL port of ArmorPaint deferred_light.shader at f6b4bbe6fe6526a24308961884adb684a33f868f (zlib).
        vec3 environmentIrradiance(vec3 direction) {
            vec3 n = environmentDirection(direction);
            vec3 p = vec3(n.x, -n.z, n.y);
            vec3 value = 0.429043 * hdrSh[8] * (p.x * p.x - p.y * p.y)
                + hdrSh[6] * (0.743125 * p.z * p.z - 0.247708)
                + 0.886227 * hdrSh[0]
                + 0.858086 * (hdrSh[4] * p.x * p.y + hdrSh[7] * p.x * p.z + hdrSh[5] * p.y * p.z)
                + 1.023328 * (hdrSh[3] * p.x + hdrSh[1] * p.y + hdrSh[2] * p.z);
            return max(vec3(0.0), value / 3.14159265);
        }
        vec3 environmentRadiance(vec3 direction, float rough) {
            direction = environmentDirection(direction);
            vec2 coord = vec2(atan(direction.x, -direction.z) / 6.283185 + 0.5,
                acos(clamp(direction.y, -1.0, 1.0)) / 3.141593);
            return textureLod(hdriTex, coord, rough * hdrMaxLod).rgb;
        }
        void main() {
            if (background != 0) {
                float t = 1.0 - base.y;
                vec3 rgb = environment == 1 ? mix(vec3(0.93,0.94,0.96),vec3(0.72,0.73,0.76),t)
                    : environment == 2 ? mix(vec3(0.57,0.71,0.86),vec3(0.90,0.89,0.84),clamp(t*1.6,0.0,1.0))
                    : mix(vec3(0.145,0.157,0.176),vec3(0.082,0.094,0.114),t);
                if (floorEnabled != 0) {
                    rgb *= 1.0 - 0.16 * smoothstep(0.58, 0.95, t);
                    if (shadowEnabled != 0) {
                        vec2 delta = (base - vec2(0.5, 0.19)) * vec2(3.2, 20.0);
                        rgb *= 1.0 - 0.5 * exp(-dot(delta, delta));
                    }
                }
                if (environment == 4 && hasBackdrop != 0) {
                    vec2 coord = (vec2(base.x, 1.0 - base.y) - 0.5) * backgroundAspect + 0.5;
                    vec4 backdrop = texture(paintTex, coord);
                    rgb = mix(rgb, backdrop.rgb, backdrop.a);
                }
                outputColor = environment == 3 ? vec4(0.0) : vec4(rgb, 1.0);
                return;
            }
            vec2 sourceUv = place(base, basePlacement, baseSampling);
            vec4 color = baseColor;
            if (painted != 0 && hasPaint != 0 && mode == 0) {
                vec4 ink = libreCorsa != 0 ? libreCorsaPaint() : texture(paintTex, paint);
                color = vec4(libreCorsa != 0 ? ink.rgb : linearColor(ink.rgb), color.a * ink.a);
            } else if (hasBase != 0 && mode == 0) {
                vec4 ink = texture(baseTex, sourceUv);
                color *= vec4(linearColor(ink.rgb), ink.a);
            }
            if (hasOpacity != 0 && mode == 0) color.a *= texture(opacityTex, sourceUv).r;
            if (alphaMode == 1 && color.a < cutoff) discard;
            if (alphaMode != 2) color.a = 1.0;
            if (color.a < 0.001) discard;
            vec3 n = normalize(vertexNormal);
            if (n.z > 0.0) n = -n;
            if (hasNormal != 0 && mode == 0) {
                vec2 uv = place(bump, normalPlacement, normalSampling);
                vec3 dx = dFdx(viewPosition), dy = dFdy(viewPosition);
                vec2 du = dFdx(bump), dv = dFdy(bump);
                float determinant = du.x * dv.y - du.y * dv.x;
                if (abs(determinant) > 1e-10) {
                    vec3 t = normalize((dx * dv.y - dy * du.y) * sign(determinant));
                    t = normalize(t - n * dot(t, n));
                    vec3 normalMap = texture(normalTex, uv).rgb * 2.0 - 1.0;
                    n = normalize(t * normalMap.x * normalStrength + cross(n, t) * normalMap.y
                        * sign(determinant) * normalStrength + n * normalMap.z);
                }
            }
            float m = metallic, r = roughness;
            if (hasMetal != 0) {
                vec3 mr = texture(metalTex, place(metal, metalPlacement, metalSampling)).rgb;
                m *= mr.b; r *= mr.g;
            }
            if (finishMode == 1) { m = 0.0; r = 0.9; }
            if (finishMode == 2) { m = 0.0; r = 0.55; }
            if (finishMode == 3) { m = 0.0; r = 0.15; }
            if (finishMode == 4) { m = 0.82; r = 0.25; }
            if (finishMode == 5) { m = 0.13; r = 0.35; }
            if (finishMode == 5 || (finishMode == 0 && proceduralCarbon != 0)) {
                vec3 axis = transpose(mat3(rotation)) * n;
                float footprint = max(length(dFdx(modelPosition)), length(dFdy(modelPosition)));
                float strength = 1.0 - clamp((footprint * 145.0 - 0.2) / 0.8, 0.0, 1.0);
                float weave = dot(axis * axis, vec3(carbonWeave(modelPosition.yz), carbonWeave(modelPosition.xz), carbonWeave(modelPosition.xy)));
                color.rgb *= 0.74 + 0.23 * strength * weave;
            }
            if (finishMode == 6) { m = 0.0; r = 0.09; }
            m = clamp(m, 0.0, 1.0); r = clamp(r, 0.0, 1.0);
            float occ = hasAo != 0 && mode == 0
                ? mix(1.0, texture(aoTex, place(ao, aoPlacement, aoSampling)).r, aoStrength) : 1.0;
            vec3 emitted = mode == 0 ? emissionFactor : vec3(0.0);
            if (hasEmission != 0) emitted *= linearColor(texture(emissionTex, place(emission, emissionPlacement, emissionSampling)).rgb);
            if (mode == 5) { color = vec4(0.56, 0.58, 0.62, 1.0); m = 0.0; r = 0.8; }
            vec3 keyLight = dot(keyDirection,keyDirection) == 0.0 ? rotatedLight(vec3(-0.45,0.75,-0.65)) : keyDirection;
            vec3 fillLight = dot(fillDirection,fillDirection) == 0.0 ? rotatedLight(vec3(0.9,0.2,0.55)) : fillDirection;
            vec2 lightGain = lights;
            if (lightDistances.x > 0.0) {
                vec3 delta = keyLight * lightDistances.x - viewPosition;
                float dist = max(length(delta), 0.001);
                keyLight = delta / dist;
                lightGain.x *= pow(lightDistances.x / dist, 2.0);
            }
            if (lightDistances.y > 0.0) {
                vec3 delta = fillLight * lightDistances.y - viewPosition;
                float dist = max(length(delta), 0.001);
                fillLight = delta / dist;
                lightGain.y *= pow(lightDistances.y / dist, 2.0);
            }
            vec3 view = vec3(0.0,0.0,-1.0);
            vec3 halfVector = keyLight + view;
            float nh = dot(halfVector,halfVector) > 1e-8 ? max(0.0, dot(n, normalize(halfVector))) : 0.0;
            float grazing = pow(1.0-clamp(dot(n,view),0.0,1.0),5.0);
            if (finishMode == 6 && mode != 5) color.a *= 0.32 + (reflections != 0 ? 0.60 * grazing : 0.0);
            vec3 fresnel = mix(mix(vec3(0.04), color.rgb, m), vec3(1.0), grazing);
            float ambient = (environment == 2 ? 0.56 : 0.32) * occ;
            vec3 diffuse = 0.55 * lightGain.x * max(0.0,dot(n,keyLight)) * keyColor + 0.23 * lightGain.y * max(0.0,dot(n,fillLight)) * fillColor;
            float localCoat = coat;
            if (hasCoat != 0) localCoat *= texture(coatTex, place(varnish, coatPlacement, coatSampling)).r;
            float localCoatRoughness = coatRoughness;
            if (hasCoatRoughness != 0) localCoatRoughness *= texture(coatRoughnessTex,
                place(varnishRoughness, coatRoughnessPlacement, coatRoughnessSampling)).g;
            localCoatRoughness = clamp(localCoatRoughness,0.0,1.0);
            float film = reflections != 0 ? clamp(localCoat,0.0,1.0) * (0.04+0.96*grazing) : 0.0;
            vec3 lamp = lightGain.x * keyColor;
            vec3 reflection = reflections != 0 ? pow(nh,2.0+120.0*(1.0-r)*(1.0-r)) * (1.0-0.65*r) * fresnel * lamp : vec3(0.0);
            vec3 clearcoat = film > 0.0 ? film * 0.70 * (1.0 - 0.65 * localCoatRoughness)
                * pow(nh, 2.0 + 115.0 * (1.0 - localCoatRoughness) * (1.0 - localCoatRoughness)) * lamp : vec3(0.0);
            if (hasHdri != 0) {
                diffuse += ambient * environmentIrradiance(n);
                if (reflections != 0) {
                    vec3 reflected = reflect(-view,n);
                    reflection += 0.17 * fresnel * environmentRadiance(reflected,r) / (1.0+r);
                    if (film > 0.0) clearcoat += 0.17 * film * environmentRadiance(reflected,localCoatRoughness) / (1.0+localCoatRoughness);
                }
            } else diffuse += vec3(ambient);
            vec3 shaded = unlit != 0 && mode == 0 && finishMode == 0 ? color.rgb
                : (color.rgb*diffuse*(1.0-0.25*m)+reflection)*(1.0-film)+clearcoat+emitted;
            if (scenery != 0 && shadowEnabled != 0) {
                float radius = length((modelPosition.xz - contactFootprint.xy) / contactFootprint.zw);
                float footprint = 1.0 - smoothstep(0.64,1.28,radius);
                float height = 1.0 - smoothstep(0.006,0.09,abs(modelPosition.y-contactGround));
                shaded *= 1.0 - 0.63 * footprint * height;
            }
            vec3 rgb = displayColor(shaded*whiteGain*exp2(exposure));
            if (mode == 4) {
                vec3 edge = smoothstep(vec3(0.0), fwidth(bary) * 1.4, bary);
                rgb = mix(vec3(0.55,0.84,1.0),vec3(0.125,0.16,0.2),min(edge.x,min(edge.y,edge.z)));
            }
            vec2 islandPixel = vec2(mod(max(0.0,islandId), islandsSize.x), floor(max(0.0,islandId)/islandsSize.x));
            bool selected = islandId >= 0.0 && hasSelection != 0 && (hasIslands != 0
                ? texture(islandsTex,(islandPixel+0.5)/islandsSize).r > 0.5 : texture(selectionTex, paint).r > 0.0);
            if (selected) rgb = mix(rgb,vec3(1.0,0.84,0.36),0.25);
            if (showHover != 0 && (hoverIsland < 0.0 ? hoverSurface == surfaceId : hoverIsland == islandId))
                rgb = mix(rgb,vec3(0.42,0.9,0.94),0.24);
            if (islandId >= 0.0 && paint.x >= selectionBox.x && paint.y >= selectionBox.y
                && paint.x <= selectionBox.z && paint.y <= selectionBox.w) rgb = mix(rgb,vec3(0.36,0.92,1.0),0.5);
            outputColor = vec4(rgb, color.a);
        }
        """;
}
