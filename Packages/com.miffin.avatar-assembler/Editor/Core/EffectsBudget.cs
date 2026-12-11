using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Trims effects and physics to the rank being generated: particle systems (and their total particle
    /// count), lights, physics colliders and rigidbodies, audio sources, cloth, trail and line renderers.
    /// Avatars often ship AFK fire, glow lights or sound effects that alone make a scene Very Poor.
    /// The Full scene keeps everything.
    /// </summary>
    public class EffectsBudget : IAvatarPostProcessor
    {
        public int Order => 90;

        public void Process(AssembleContext ctx)
        {
            var b = RankContext.Current;
            if (b == null || b.Unlimited) return;
            var removed = new List<string>();

            // Particle systems: keep the smallest ones up to the count, then share the particle budget out.
            var systems = ctx.root.GetComponentsInChildren<ParticleSystem>(true).OrderBy(p => p.main.maxParticles).ToList();
            var drop = systems.Skip(b.particleSystems).ToList();
            foreach (var p in drop) RemoveParticleSystem(p);
            if (drop.Count > 0) removed.Add($"{drop.Count} particle system(s)");
            var kept = systems.Take(b.particleSystems).ToList();
            var total = kept.Sum(p => p.main.maxParticles);
            if (kept.Count > 0 && total > b.particles)
            {
                // Shared out in proportion, then trimmed from the biggest so the sum never goes over the limit.
                var caps = kept.Select(p => Mathf.Max(1, (int)((long)p.main.maxParticles * b.particles / total))).ToArray();
                while (caps.Sum() > b.particles)
                {
                    var i = System.Array.IndexOf(caps, caps.Max());
                    if (caps[i] <= 1) break;
                    caps[i]--;
                }
                for (var i = 0; i < kept.Count; i++)
                {
                    var main = kept[i].main;
                    main.maxParticles = caps[i];
                }
                removed.Add($"particles capped to {b.particles} in total");
            }
            foreach (var p in kept)
            {
                if (!b.particleTrails) { var t = p.trails; t.enabled = false; }
                if (!b.particleCollision) { var c = p.collision; c.enabled = false; }
            }

            Trim<Light>(ctx.root, b.lights, "light(s)", removed);
            Trim<AudioSource>(ctx.root, b.audioSources, "audio source(s)", removed);
            Trim<Cloth>(ctx.root, b.cloths, "cloth(s)", removed);
            Trim<TrailRenderer>(ctx.root, b.trailRenderers, "trail renderer(s)", removed);
            Trim<LineRenderer>(ctx.root, b.lineRenderers, "line renderer(s)", removed);
            // Joints need their rigidbody, so they go first.
            var bodies = ctx.root.GetComponentsInChildren<Rigidbody>(true).Skip(b.rigidbodies).ToList();
            foreach (var r in bodies)
            {
                foreach (var j in r.GetComponents<Joint>()) Object.DestroyImmediate(j);
                Object.DestroyImmediate(r);
            }
            if (bodies.Count > 0) removed.Add($"{bodies.Count} rigidbody(s)");
            Trim<Collider>(ctx.root, b.physicsColliders, "physics collider(s)", removed);

            if (removed.Count > 0)
                ctx.result.Add(CheckSeverity.Ok, $"{b.name} effects budget: removed {string.Join(", ", removed)}.");
        }

        private static void RemoveParticleSystem(ParticleSystem p)
        {
            var r = p.GetComponent<ParticleSystemRenderer>();
            Object.DestroyImmediate(p);
            if (r != null) Object.DestroyImmediate(r);
        }

        private static void Trim<T>(GameObject root, int keep, string label, List<string> removed) where T : Component
        {
            var extra = root.GetComponentsInChildren<T>(true).Skip(keep).ToList();
            foreach (var c in extra) Object.DestroyImmediate(c);
            if (extra.Count > 0) removed.Add($"{extra.Count} {label}");
        }
    }
}
