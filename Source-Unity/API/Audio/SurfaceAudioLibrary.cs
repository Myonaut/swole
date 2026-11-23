using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.API.Unity.Audio
{
    [CreateAssetMenu(fileName = "SurfaceAudioLibrary", menuName = "Swole/Audio/Surface Audio Library")]
    public class SurfaceAudioLibrary : ScriptableObject
    {
        [Serializable]
        public class SurfaceAudioEntry
        {
            public string entryName;
            [Tooltip("Surface tags that describe this sound (e.g., 'Wood', 'Hollow', 'Wet', 'Gravel').")]
            public List<string> tags = new List<string>();
            [Tooltip("Breaks ties when two entries match the same number of surface tags.")]
            public int priority = 0;
            public List<AudioClip> clips = new List<AudioClip>();
        }

        [Header("Fallback")]
        [SerializeField] private List<AudioClip> fallbackClips = new List<AudioClip>();

        [Header("Entries")]
        [SerializeField] private List<SurfaceAudioEntry> entries = new List<SurfaceAudioEntry>();

        private Dictionary<SurfaceAudioEntry, HashSet<string>> _normalizedTagCache;

        private void OnEnable()
        {
            RebuildCache();
        }

        public void RebuildCache()
        {
            _normalizedTagCache = new Dictionary<SurfaceAudioEntry, HashSet<string>>();
            foreach (var entry in entries)
            {
                var tagSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in entry.tags)
                {
                    if (!string.IsNullOrWhiteSpace(t))
                    {
                        tagSet.Add(t.Trim());
                    }
                }
                _normalizedTagCache[entry] = tagSet;
            }
        }

        /// <summary>
        /// Scores entries against the detected surface tags and returns a random clip from the best match.
        /// </summary>
        public AudioClip GetClip(IEnumerable<string> surfaceTags)
        {
            if (_normalizedTagCache == null)
            {
                RebuildCache();
            }

            var detectedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (surfaceTags != null)
            {
                foreach (var t in surfaceTags)
                {
                    if (!string.IsNullOrWhiteSpace(t))
                    {
                        detectedTags.Add(t.Trim());
                    }
                }
            }

            SurfaceAudioEntry bestEntry = null;
            int bestScore = 0;
            int bestPriority = int.MinValue;

            foreach (var entry in entries)
            {
                if (entry.clips == null || entry.clips.Count == 0) continue;

                HashSet<string> entryTags = _normalizedTagCache[entry];
                if (entryTags.Count == 0) continue;

                int matches = 0;
                foreach (var tag in entryTags)
                {
                    if (detectedTags.Contains(tag))
                    {
                        matches++;
                    }
                }

                if (matches > 0)
                {
                    // Favor highest match count -> highest priority -> fewest unmatched tags on the entry
                    if (matches > bestScore ||
                       (matches == bestScore && entry.priority > bestPriority) ||
                       (matches == bestScore && entry.priority == bestPriority && bestEntry != null && entryTags.Count < _normalizedTagCache[bestEntry].Count))
                    {
                        bestScore = matches;
                        bestPriority = entry.priority;
                        bestEntry = entry;
                    }
                }
            }

            return bestEntry != null ? GetRandomClip(bestEntry.clips) : GetRandomClip(fallbackClips);
        }

        private AudioClip GetRandomClip(List<AudioClip> clipList)
        {
            if (clipList == null || clipList.Count == 0) return null;
            return clipList[UnityEngine.Random.Range(0, clipList.Count)];
        }
    }

}
