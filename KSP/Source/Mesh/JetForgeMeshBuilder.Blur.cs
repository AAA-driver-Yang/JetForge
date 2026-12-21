using System.Collections.Generic;
using UnityEngine;

namespace JetForge
{
    public static partial class JetForgeMeshBuilder
    {
        internal const string BlurName = "JetForgeRotorBlur";
        private static Material _blurMaterial, _bladeMaterial;

        // KSP's casing and translucent shaders both write depth at zero
        // opacity. Use a lit alpha-blended pass without depth writes for blades.
        private static Material BladeMaterial(Material metal)
        {
            if (_bladeMaterial != null) return _bladeMaterial;
            var shader = Shader.Find("Legacy Shaders/Transparent/Bumped Diffuse");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("Legacy Shaders/Transparent/Diffuse");
            if (metal == null || shader == null || !shader.isSupported || BlurMaterial() == null)
                return metal;
            _bladeMaterial = new Material(shader) {
                name = "JetForgeRotorMetal", mainTexture = metal.mainTexture,
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 1
            };
            if (metal.HasProperty("_BumpMap") && _bladeMaterial.HasProperty("_BumpMap"))
                _bladeMaterial.SetTexture("_BumpMap", metal.GetTexture("_BumpMap"));
            return _bladeMaterial;
        }

        // U is one blade pitch. Each V row is a wider angular exposure of the
        // same blade. Filtering between rows lets every engine use one texture.
        private static Material BlurMaterial()
        {
            if (_blurMaterial != null) return _blurMaterial;
            var shader = Shader.Find("KSP/Particles/Alpha Blended");
            if (shader == null || !shader.isSupported)
                shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            if (shader == null || !shader.isSupported) return null;
            const int width = 64, height = 128;
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; ++y)
            {
                float speed = y / (height - 1f);
                float sigma = Mathf.Lerp(.085f, .46f, speed);
                float contrast = Mathf.Lerp(.98f, .12f, speed);
                for (int x = 0; x < width; ++x)
                {
                    float u = (x + .5f) / width - .5f;
                    // Wrap both tails across the seam between adjacent blades.
                    float pulse = 0;
                    for (int k = -1; k <= 1; ++k)
                    {
                        float d = (u + k) / sigma;
                        pulse += Mathf.Exp(-.5f*d*d);
                    }
                    float highlight = contrast * (pulse - 2.506628f*sigma);
                    float light = .39f + .26f*highlight;
                    pixels[y*width+x] = new Color(light*.91f, light*.97f, light*1.05f,
                        Mathf.Clamp01(.29f + .32f*speed + .88f*highlight));
                }
            }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
            tex.name = BlurName;
            tex.wrapModeU = TextureWrapMode.Repeat;
            tex.wrapModeV = TextureWrapMode.Clamp;
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            _blurMaterial = new Material(shader) { name = BlurName, mainTexture = tex };
            return _blurMaterial;
        }

        private static void InstallBlur(Transform rotor, List<Vector3> vertices, int blades)
        {
            // Two quads describe the first blade. The compressor and fan use
            // different winding, so locate the root and tip by radius.
            if (vertices.Count < 8 || blades < 1 || BlurMaterial() == null) return;
            Vector3 root = Vector3.zero, tip = Vector3.zero;
            float min = float.MaxValue, max = 0;
            for (int j = 0; j < 8; ++j)
            {
                var p = vertices[j];
                float r = Mathf.Sqrt(p.x*p.x + p.z*p.z);
                if (r < min) min = r;
                if (r > max) max = r;
            }
            for (int j = 0; j < 8; ++j)
            {
                var p = vertices[j];
                float r = Mathf.Sqrt(p.x*p.x + p.z*p.z);
                if (Mathf.Abs(r-min) < .0001f) root += p * .5f;
                if (Mathf.Abs(r-max) < .0001f) tip += p * .5f;
            }
            var ring = BodyChild(rotor, BlurName);
            ring.layer = rotor.gameObject.layer;
            var filter = ring.GetComponent<MeshFilter>() ?? ring.AddComponent<MeshFilter>();
            var renderer = ring.GetComponent<MeshRenderer>() ?? ring.AddComponent<MeshRenderer>();
            renderer.enabled = false;
            renderer.sharedMaterial = _blurMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            // Particle shaders already draw both faces. A second reversed copy
            // would double the opacity. Keep span shading in vertex colours.
            const int rows = 7, stride = Segments+1;
            var positions = new Vector3[stride*rows];
            var colors = new Color32[positions.Length];
            var uv = new Vector2[positions.Length];
            var indices = new int[6*Segments*(rows-1)];
            int index = 0;
            float phase = Mathf.Atan2(root.z, root.x);
            float twist = Mathf.DeltaAngle(phase*Mathf.Rad2Deg, Mathf.Atan2(tip.z,tip.x)*Mathf.Rad2Deg)*Mathf.Deg2Rad;
            for (int j = 0; j < rows; ++j)
            {
                float r = j == 0 ? 0 : j == rows-1 ? 1 : Mathf.Lerp(.035f,.965f,(j-1)/4f);
                float radius = Mathf.Lerp(min,max,r);
                float edge = j == 0 || j == rows-1 ? 0 : 1;
                for (int i = 0; i <= Segments; ++i)
                {
                    int v = j*stride + i;
                    float a = (i%Segments)*(2*Mathf.PI/Segments);
                    positions[v] = new Vector3(radius*Mathf.Cos(a), Mathf.Lerp(root.y,tip.y,r), radius*Mathf.Sin(a));
                    uv[v] = new Vector2(.5f + blades*(i/(float)Segments - (phase+twist*r)/(2*Mathf.PI)),0);
                    float glint = .85f + .09f*Mathf.Cos(3*a + r) + .055f*Mathf.Sin(7*a - 2*r);
                    colors[v] = new Color(glint,glint,glint,edge*(1-.22f*r));
                    if (j == rows-1 || i == Segments) continue;
                    indices[index++] = v; indices[index++] = v+1; indices[index++] = v+stride;
                    indices[index++] = v+1; indices[index++] = v+stride+1; indices[index++] = v+stride;
                }
            }
            var mesh = new Mesh { name = BlurName, vertices = positions, uv = uv, colors32 = colors, triangles = indices };
            MeshRetire.Assign(filter, mesh, BlurName);
        }
    }
}
