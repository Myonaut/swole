using System;
using System.Collections.Generic;

namespace Swole
{

    /// <summary>
    /// Anything that exposes a set of descriptive tags. Matching is always trimmed and case-insensitive (see <see cref="Tags"/>).
    /// </summary>
    public interface ITaggable
    {
        public int TagCount { get; }
        public string GetTag(int index);
        public bool HasTag(string tag);
    }

    /// <summary>
    /// Centralized tag comparison helpers. All tag systems should route comparisons through here so matching rules stay consistent.
    /// </summary>
    public static class Tags
    {
        public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

        public static string Normalize(string tag) => string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();

        public static bool Equals(string tagA, string tagB)
        {
            tagA = Normalize(tagA);
            tagB = Normalize(tagB);
            if (tagA == null || tagB == null) return false;
            return string.Equals(tagA, tagB, StringComparison.OrdinalIgnoreCase);
        }

        public static bool Contains(IReadOnlyList<string> tags, string tag)
        {
            if (tags == null) return false;
            tag = Normalize(tag);
            if (tag == null) return false;

            for (int i = 0; i < tags.Count; i++) if (Equals(tags[i], tag)) return true;
            return false;
        }

        public static bool HasAny(ITaggable target, IReadOnlyList<string> tags)
        {
            if (target == null || tags == null) return false;
            for (int i = 0; i < tags.Count; i++) if (target.HasTag(tags[i])) return true;
            return false;
        }

        public static bool HasAll(ITaggable target, IReadOnlyList<string> tags)
        {
            if (tags == null) return true;
            if (target == null) return tags.Count == 0;
            for (int i = 0; i < tags.Count; i++) if (!target.HasTag(tags[i])) return false;
            return true;
        }

        public static int CountMatches(ITaggable target, IReadOnlyList<string> tags)
        {
            if (target == null || tags == null) return 0;
            int count = 0;
            for (int i = 0; i < tags.Count; i++) if (target.HasTag(tags[i])) count++;
            return count;
        }

        public static bool ContainsId(IReadOnlyList<string> ids, string id) => Contains(ids, id);

        public static IEnumerable<string> Enumerate(ITaggable target)
        {
            if (target == null) yield break;
            for (int i = 0; i < target.TagCount; i++) yield return target.GetTag(i);
        }

        /// <summary>
        /// Evaluates the standard id/required/excluded/preferred rule shape against a target.
        /// </summary>
        public static TagMatchResult Evaluate(ITaggable target, string targetId, IReadOnlyList<string> ids, IReadOnlyList<string> requiredTags, IReadOnlyList<string> excludedTags, IReadOnlyList<string> preferredTags)
        {
            var result = new TagMatchResult();
            result.hasPositiveCriteria = (ids != null && ids.Count > 0) || (requiredTags != null && requiredTags.Count > 0) || (preferredTags != null && preferredTags.Count > 0);
            result.hasRequiredTags = requiredTags != null && requiredTags.Count > 0;

            if (HasAny(target, excludedTags)) return result;
            if (!HasAll(target, requiredTags)) return result;

            result.passed = true;
            result.idMatch = !string.IsNullOrWhiteSpace(targetId) && ContainsId(ids, targetId);
            result.score = CountMatches(target, preferredTags);

            return result;
        }
    }

    public struct TagMatchResult
    {
        /// <summary>Not excluded and all required tags present.</summary>
        public bool passed;
        public bool idMatch;
        /// <summary>Number of preferred tags present.</summary>
        public int score;

        public bool hasPositiveCriteria;
        public bool hasRequiredTags;

        /// <summary>
        /// True when the query actively matched the target (passed, and matched by id, by preferred tags, or by satisfying non-empty required tags).
        /// Queries with no positive criteria never actively match.
        /// </summary>
        public bool IsMatch => passed && hasPositiveCriteria && (idMatch || score > 0 || hasRequiredTags);
    }

    /// <summary>
    /// A reusable, serializable tag query: exact ids, required tags (all), excluded tags (none), preferred tags (scored).
    /// </summary>
    [Serializable]
    public class TagQuery
    {
        public List<string> ids = new List<string>();
        public List<string> requiredTags = new List<string>();
        public List<string> excludedTags = new List<string>();
        public List<string> preferredTags = new List<string>();

        public bool IsEmpty => (ids == null || ids.Count == 0) && (requiredTags == null || requiredTags.Count == 0) && (excludedTags == null || excludedTags.Count == 0) && (preferredTags == null || preferredTags.Count == 0);

        public TagMatchResult Evaluate(ITaggable target, string targetId = null) => Tags.Evaluate(target, targetId, ids, requiredTags, excludedTags, preferredTags);

        public bool Matches(ITaggable target, string targetId = null) => Evaluate(target, targetId).IsMatch;
    }

    /// <summary>
    /// A runtime case-insensitive tag set, useful for wrapping detected/aggregated tags as an <see cref="ITaggable"/>.
    /// </summary>
    public class TagSet : ITaggable
    {
        protected readonly HashSet<string> set = new HashSet<string>(Tags.Comparer);
        protected readonly List<string> ordered = new List<string>();

        public TagSet() { }
        public TagSet(IEnumerable<string> tags) { AddRange(tags); }

        public int TagCount => ordered.Count;
        public string GetTag(int index) => index < 0 || index >= ordered.Count ? string.Empty : ordered[index];
        public bool HasTag(string tag)
        {
            tag = Tags.Normalize(tag);
            return tag != null && set.Contains(tag);
        }

        public bool Add(string tag)
        {
            tag = Tags.Normalize(tag);
            if (tag == null || !set.Add(tag)) return false;
            ordered.Add(tag);
            return true;
        }

        public void AddRange(IEnumerable<string> tags)
        {
            if (tags == null) return;
            foreach (var tag in tags) Add(tag);
        }

        public void AddRange(ITaggable taggable)
        {
            if (taggable == null) return;
            for (int i = 0; i < taggable.TagCount; i++) Add(taggable.GetTag(i));
        }

        public void Clear()
        {
            set.Clear();
            ordered.Clear();
        }
    }

}
