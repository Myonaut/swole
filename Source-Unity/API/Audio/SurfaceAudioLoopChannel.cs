using UnityEngine;
using UnityEngine.Audio;

namespace Swole.API.Unity.Audio
{

    public class SurfaceAudioLoopChannel
    {
        public AudioSource ActiveSource { get; private set; }
        public AudioSource FadingOutSource { get; private set; }
        public AudioClip CurrentClip { get; private set; }

        public float TargetVolume { get; set; }
        public float TargetPitch { get; set; } = 1f;

        public SurfaceAudioLoopChannel(GameObject host, string label, float spatialBlend, AudioMixerGroup outputGroup = null)
        {
            ActiveSource = CreateSource(host, $"{label}_A", spatialBlend, outputGroup);
            FadingOutSource = CreateSource(host, $"{label}_B", spatialBlend, outputGroup);
        }

        private static AudioSource CreateSource(GameObject host, string name, float spatialBlend, AudioMixerGroup outputGroup)
        {
            GameObject child = new GameObject(name);
            child.transform.SetParent(host.transform, false);
            AudioSource src = child.AddComponent<AudioSource>();
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = spatialBlend;
            src.outputAudioMixerGroup = outputGroup;
            src.volume = 0f;
            return src;
        }

        public void SwapClip(AudioClip newClip)
        {
            if (newClip == CurrentClip) return;
            CurrentClip = newClip;

            AudioSource temp = FadingOutSource;
            FadingOutSource = ActiveSource;
            ActiveSource = temp;

            ActiveSource.clip = newClip;
            ActiveSource.volume = 0f;

            if (newClip != null)
            {
                ActiveSource.time = Random.Range(0f, Mathf.Max(0f, newClip.length - 0.05f));
                ActiveSource.Play();
            }
            else
            {
                ActiveSource.Stop();
            }
        }

        public void UpdateAudio(float dt, float fadeSpeed, float crossfadeSpeed)
        {
            if (FadingOutSource.isPlaying)
            {
                FadingOutSource.volume = Mathf.MoveTowards(FadingOutSource.volume, 0f, crossfadeSpeed * dt);
                if (FadingOutSource.volume <= 0.001f)
                {
                    FadingOutSource.Stop();
                    FadingOutSource.clip = null;
                }
            }

            if (ActiveSource.clip != null)
            {
                if (!ActiveSource.isPlaying && TargetVolume > 0.001f)
                {
                    ActiveSource.Play();
                }

                ActiveSource.volume = Mathf.MoveTowards(ActiveSource.volume, TargetVolume, fadeSpeed * dt);
                ActiveSource.pitch = Mathf.Lerp(ActiveSource.pitch, TargetPitch, fadeSpeed * dt);

                if (ActiveSource.isPlaying && ActiveSource.volume <= 0.001f && TargetVolume <= 0.001f)
                {
                    ActiveSource.Stop();
                }
            }
        }
    }

}
