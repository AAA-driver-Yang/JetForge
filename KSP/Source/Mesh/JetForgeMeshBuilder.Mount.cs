using System.Collections.Generic;
using JetForge.Core;
using UnityEngine;

namespace JetForge
{
    public static partial class JetForgeMeshBuilder
    {
        internal const string RotorName = "JetForgeRotor";
        private const string HullName = "JetForgeHull";

        // GetComponentInParent skips inactive editor clones in KSP's Unity.
        private static Part OwningPart(Transform node)
        {
            for (; node != null; node = node.parent)
            {
                Part owner = node.GetComponent<Part>();
                if (owner != null) return owner;
            }
            return null;
        }

        private static GameObject BodyChild(Transform body, string name)
        {
            Transform t = body.Find(name);
            if (t != null) return t.gameObject;
            var child = new GameObject(name);
            child.transform.SetParent(body, false);
            return child;
        }

        private static void InstallRotor(Part part, Transform body, MeshAcc rotor, EngineDesignData design)
        {
            var engine = part.FindModuleImplementing<KSP.ModuleJetForgeEngine>();
            if (rotor.V.Count == 0)
            {
                Transform old = body.Find(RotorName);
                if (old != null) old.gameObject.SetActive(false);
                if (engine != null) engine.BindRotor(null);
                return;
            }
            var go = BodyChild(body, RotorName);
            go.layer = body.gameObject.layer;
            go.SetActive(true);
            var filter = go.GetComponent<MeshFilter>() ?? go.AddComponent<MeshFilter>();
            var renderer = go.GetComponent<MeshRenderer>() ?? go.AddComponent<MeshRenderer>();
            MeshRetire.Assign(filter, rotor.ToMesh(RotorName), RotorName);
            renderer.sharedMaterial = BladeMaterial(PickMaterials(part)[SubCold]);
            renderer.enabled = true;
            if (renderer.sharedMaterial == _bladeMaterial && _bladeMaterial != null)
                InstallBlur(go.transform, rotor.V, design.HasFan ? BladesOf(design) : DetailSpec.RotorBlades(design.Detail));
            if (engine != null) engine.BindRotor(go.transform);
        }

        // Intersect the same profiles used to build the visible shell. Disjoint
        // sections avoid a single convex hull bridging the bypass/core step.
        private static float Envelope(List<List<Profile>> groups, float y, Dims m, EngineDesignData d)
        {
            float radius = 0;
            foreach (var group in groups)
            foreach (var profile in group)
            {
                if (profile == null) continue;
                var pts = profile.Points;
                for (int k = 1; k < pts.Count; ++k)
                {
                    Vector2 a = pts[k-1], b = pts[k];
                    if (y < Mathf.Min(a.x,b.x) || y > Mathf.Max(a.x,b.x)) continue;
                    float r = a.x == b.x ? Mathf.Max(a.y,b.y) :
                        Mathf.Lerp(a.y,b.y,(y-a.x)/(b.x-a.x));
                    radius = Mathf.Max(radius, r);
                }
            }
            if (m.PetalLength > 0 && y <= m.YHinge)
                radius = Mathf.Max(radius, Mathf.Lerp(NozzleExitR(m,d), m.RBarrel,
                    Mathf.InverseLerp(m.YOut,m.YHinge,y)));
            return radius > .01f ? radius : m.RCore;
        }

        private static void BuildHulls(Mesh[] hulls, List<List<Profile>> groups, Dims m, EngineDesignData d, List<Vector3> skin)
        {
            float nose = Mathf.Clamp(m.HighBypass ? m.YBypass - .006f*m.L : m.YFan,
                m.YOut + .25f*m.L, m.YIn - .05f*m.L);
            float tail = Mathf.Clamp(m.YAb, m.YOut + .08f*m.L, nose - .08f*m.L);
            float[] ends = { m.YIn, nose, tail, m.YOut };
            const int sides = 20, rows = 5;
            // Start with the nominal casing and allow local protrusions to
            // expand only the adjacent rings. One pass, only at design changes.
            var radii = new float[3, rows];
            for (int h = 0; h < 3; ++h)
            for (int i = 0; i < rows; ++i)
            {
                float station = Mathf.Lerp(ends[h], ends[h+1], i/(rows-1f));
                if (h == 1 && i == 0 && m.HighBypass) station -= .001f*m.L;
                radii[h,i] = Envelope(groups, station, m, d);
            }
            foreach (var point in skin)
            {
                int h = point.y >= nose ? 0 : point.y >= tail ? 1 : 2;
                float pos = Mathf.InverseLerp(ends[h],ends[h+1],point.y)*(rows-1);
                int k = Mathf.Min(rows-2, (int)pos);
                float b = pos-k, a = 1-b;
                float current = a*radii[h,k] + b*radii[h,k+1];
                float rr = point.x*point.x + point.z*point.z;
                if (rr <= current*current) continue;
                float extra = (Mathf.Sqrt(rr)-current)/(a*a+b*b);
                radii[h,k] += extra*a;
                radii[h,k+1] += extra*b;
            }
            for (int h = 0; h < hulls.Length; h++)
            {
                var v = new Vector3[sides*rows];
                var faces = new List<int>(6*(rows*sides-2));
                for (int i = 0; i < rows; i++)
                {
                    float y = Mathf.Lerp(ends[h], ends[h+1], i/(rows-1f));
                    // Overlap internal seams by a millimetre on either side.
                    if (h > 0 && i == 0) y += .001f;
                    if (h < 2 && i == rows-1) y -= .001f;
                    float r = radii[h,i] * 1.0125f; // circumscribed 20-gon
                    for (int j = 0; j < sides; j++)
                    {
                        int a = i*sides+j, b = i*sides+(j+1)%sides;
                        float angle = j * (2f*Mathf.PI/sides);
                        v[a] = new Vector3(r*Mathf.Cos(angle),y,r*Mathf.Sin(angle));
                        if (i == rows-1) continue;
                        faces.Add(a); faces.Add(b); faces.Add(a+sides);
                        faces.Add(b); faces.Add(b+sides); faces.Add(a+sides);
                    }
                }
                int end = (rows-1)*sides;
                for (int j = 1; j < sides-1; j++)
                {
                    faces.Add(0); faces.Add(j+1); faces.Add(j);
                    faces.Add(end); faces.Add(end+j); faces.Add(end+j+1);
                }
                var mesh = new Mesh { name = HullName+h, vertices = v };
                mesh.SetTriangles(faces,0);
                hulls[h] = mesh;
            }
        }

        private static void InstallHulls(Part part, Transform body, Mesh[] hulls)
        {
            var host = HostFor(part);
            var originals = host.GetComponentsInChildren<Collider>(true);
            int layer = part.gameObject.layer;
            MeshCollider primary = null;
            for (int i = 0; i < hulls.Length; ++i)
            {
                var go = BodyChild(body,HullName+i);
                go.layer = layer;
                var c = go.GetComponent<MeshCollider>() ?? go.AddComponent<MeshCollider>();
                c.convex = true;
                var owner = go.GetComponent<JetForgeMeshOwner>() ?? go.AddComponent<JetForgeMeshOwner>();
                if (c.sharedMesh != null) MeshRetire.Retire(c.sharedMesh);
                owner.Hull = c;
                owner.Generated = c.sharedMesh = hulls[i];
                c.enabled = true;
                if (i == 1) primary = c;
            }
            foreach (var c in originals)
            {
                if (c == null || c.isTrigger || c.transform.IsChildOf(body) ||
                    OwningPart(c.transform) != part) continue;
                c.enabled = false;
            }
            part.collider = primary;
        }
    }
}
