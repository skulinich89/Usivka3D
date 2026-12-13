using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Sloboda.Game
{
    /// <summary>Cross-fades named clips on an imported model without needing an Animator Controller.</summary>
    public sealed class ActorAnimator : MonoBehaviour
    {
        public string[] names;
        public AnimationClip[] clips;

        PlayableGraph graph;
        AnimationMixerPlayable mixer;
        AnimationClipPlayable[] plays;
        int cur, shot = -1;
        float curSpeed = 1, shotLeft;

        void Awake()
        {
            var animator = GetComponentInChildren<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullCompletely;
            graph = PlayableGraph.Create(name);
            mixer = AnimationMixerPlayable.Create(graph, clips.Length);
            AnimationPlayableOutput.Create(graph, "out", animator).SetSourcePlayable(mixer);
            plays = new AnimationClipPlayable[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                plays[i] = AnimationClipPlayable.Create(graph, clips[i]);
                plays[i].SetTime(UnityEngine.Random.value * clips[i].length);
                graph.Connect(plays[i], 0, mixer, i);
                mixer.SetInputWeight(i, i == 0 ? 1 : 0);
            }
        }

        void OnEnable() { if (graph.IsValid()) graph.Play(); }
        void OnDisable() { if (graph.IsValid()) graph.Stop(); }
        void OnDestroy() { if (graph.IsValid()) graph.Destroy(); }

        int Index(string n) => Array.IndexOf(names, n);

        public void Play(string n, float speed = 1)
        {
            int i = Index(n);
            if (i < 0) return;
            cur = i;
            curSpeed = speed;
        }

        /// <summary>Play once over whatever else is going on. With hold, stay on the last frame.</summary>
        public void Shot(string n, float speed = 1, bool hold = false)
        {
            int i = Index(n);
            if (i < 0) return;
            shot = i;
            shotLeft = hold ? 1e6f : clips[i].length / speed - .12f;
            plays[i].SetTime(0);
            plays[i].SetSpeed(speed);
        }

        public void ClearShot() => shot = -1;

        void Update()
        {
            float dt = Time.deltaTime;
            if (shot >= 0 && (shotLeft -= dt) <= 0) shot = -1;
            int want = shot >= 0 ? shot : cur;
            plays[cur].SetSpeed(curSpeed);
            float total = 0;
            for (int i = 0; i < plays.Length; i++)
            {
                float w = Mathf.MoveTowards(mixer.GetInputWeight(i), i == want ? 1 : 0, dt * 6);
                mixer.SetInputWeight(i, w);
                total += w;
                double len = clips[i].length;
                if (i == shot) { if (plays[i].GetTime() > len - .02) plays[i].SetTime(len - .02); }
                else if (plays[i].GetTime() > len) plays[i].SetTime(plays[i].GetTime() % len);
            }
            if (total > .001f && total < .999f) mixer.SetInputWeight(want, mixer.GetInputWeight(want) + 1 - total);
        }
    }
}
