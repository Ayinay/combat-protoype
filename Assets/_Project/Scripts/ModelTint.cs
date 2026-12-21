using System.Collections.Generic;
using UnityEngine;

public class ModelTint
{
    struct Entry
    {
        public Material mat;
        public int id;
        public Color original;
    }

    readonly List<Entry> entries = new List<Entry>();

    public ModelTint(IEnumerable<Renderer> renderers)
    {
        foreach (Renderer r in renderers)
        {
            foreach (Material m in r.materials) // per-object copies, so shared assets stay untouched
            {
                int id = m.HasProperty("_BaseColor") ? Shader.PropertyToID("_BaseColor")
                       : m.HasProperty("_Color") ? Shader.PropertyToID("_Color")
                       : -1;
                if (id == -1) continue;

                entries.Add(new Entry { mat = m, id = id, original = m.GetColor(id) });
            }
        }
    }

    // tint: a lasting color (e.g. invincible blue), flash: a short burst (e.g. damage red)
    public void Apply(Color tint, float tintAmount, Color flash, float flashAmount)
    {
        foreach (Entry e in entries)
        {
            Color c = Color.Lerp(e.original, tint, tintAmount);
            c = Color.Lerp(c, flash, flashAmount);
            e.mat.SetColor(e.id, c);
        }
    }
}