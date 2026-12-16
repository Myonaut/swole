using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.API.Unity.Audio
{
    [CreateAssetMenu(fileName = "SurfaceAudioLibrary", menuName = "Swole/Audio/Surface Audio Library")]
    public class SurfaceAudioLibrary : ScriptableObject
    {
        [Serializable]
        public class SurfaceAudioEntry : ITaggable
        {
            public string entryName;
            [Tooltip("Surface tags that describe this sound (e.g., 'Wood', 'Hollow', 'Wet', 'Gravel').")]
            public List<string> tags = new List<string>();
            [Tooltip("Breaks ties when two entries match the same number of surface tags.")]
            public int priority = 0;
            public List<AudioClip> clips = new List<AudioClip>();

            public int TagCount => tags == null ? 0 : tags.Count;
            public string GetTag(int index) => tags == null || index < 0 || index >= tags.Count ? string.Empty : tags[index];
            public bool HasTag(string tag) => Tags.Contains(tags, tag);
        }

        [Header("Fallback")]
        [SerializeField] private List<AudioClip> fallbackClips = new List<AudioClip>();

        [Header("Entries")]
        [SerializeField] private List<SurfaceAudioEntry> entries = new List<SurfaceAudioEntry>();

        private Dictionary<SurfaceAudioEntry, TagSet> _normalizedTagCache;

        private void OnEnable()
        {
            RebuildCache();
        }

        public void RebuildCache()
        {
            _normalizedTagCache = new Dictionary<SurfaceAudioEntry, TagSet>();
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                _normalizedTagCache[entry] = new TagSet(entry.tags);
            }
        }

        /// <summary>
        /// Scores entries against the detected surface tags and returns a random clip from the best match.
        /// </summary>
        public AudioClip GetClip(IEnumerable<string> surfaceTags) => GetClip(new TagSet(surfaceTags));

        /// <summary>
        /// Scores entries against the detected surface tags and returns a random clip from the best match.
        /// </summary>
        public AudioClip GetClip(ITaggable detectedTags)
        {
            if (_normalizedTagCache == null)
            {
                RebuildCache();
            }

            SurfaceAudioEntry bestEntry = null;
            int bestScore = 0;
            int bestPriority = int.MinValue;
            int bestTagCount = int.MaxValue;

            foreach (var entry in entries)
            {
                if (entry == null || entry.clips == null || entry.clips.Count == 0) continue;

                if (!_normalizedTagCache.TryGetValue(entry, out var entryTags))
                {
                    entryTags = new TagSet(entry.tags);
                    _normalizedTagCache[entry] = entryTags;
                }
                if (entryTags.TagCount == 0) continue;

                int matches = 0;
                for (int i = 0; i < entryTags.TagCount; i++) if (detectedTags != null && detectedTags.HasTag(entryTags.GetTag(i))) matches++;

                if (matches > 0)
                {
                    // Favor highest match count -> highest priority -> fewest unmatched tags on the entry
                    if (matches > bestScore ||
                       (matches == bestScore && entry.priority > bestPriority) ||
                       (matches == bestScore && entry.priority == bestPriority && entryTags.TagCount < bestTagCount))
                    {
                        bestScore = matches;
                        bestPriority = entry.priority;
                        bestTagCount = entryTags.TagCount;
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
