#if (UNITY_EDITOR || UNITY_STANDALONE)

using System.Collections.Generic;

using UnityEngine;

namespace Swole.API.Unity
{
    /// <summary>
    /// Implemented by components that procedurally modify an animated character on top of its animation (breathing, jiggle physics, etc.).
    /// Procedural animation conflicts with pose recording, so the animation editor uses this to decide when each component should be active.
    /// </summary>
    public interface IProcedurallyAnimated
    {
        /// <summary>
        /// True if the procedural animation is currently running.
        /// </summary>
        bool IsProceduralAnimationActive { get; }

        /// <summary>
        /// Turns the procedural animation on or off. Turning it off should also remove any lingering offsets it applied where possible.
        /// </summary>
        void SetProceduralAnimationActive(bool active);

        /// <summary>
        /// If true, the procedural animation is never active in the animation editor, even during playback.
        /// </summary>
        bool AlwaysDisabledInAnimationEditor => false;

        /// <summary>
        /// If true, the procedural animation is active while the animation editor is playing back animations. Ignored if <see cref="AlwaysDisabledInAnimationEditor"/> is true.
        /// </summary>
        bool EnabledDuringAnimationEditorPlayback => true;

        /// <summary>
        /// If true, the procedural animation is inactive in the animation editor while it is not playing back animations. This should almost always be true since procedural animation conflicts with pose recording.
        /// </summary>
        bool DisabledWhileNotInPlayback => true;
    }

    public static class ProceduralAnimationUtils
    {
        /// <summary>
        /// Determines whether a procedural animation component should be active in the animation editor.
        /// </summary>
        public static bool ShouldBeActiveInAnimationEditor(this IProcedurallyAnimated procedural, bool isPlayback)
        {
            if (procedural == null || procedural.AlwaysDisabledInAnimationEditor) return false;
            return isPlayback ? procedural.EnabledDuringAnimationEditorPlayback : !procedural.DisabledWhileNotInPlayback;
        }

        /// <summary>
        /// Applies the animation editor activation rules to a single component.
        /// </summary>
        public static void ApplyAnimationEditorState(this IProcedurallyAnimated procedural, bool isPlayback)
        {
            if (procedural == null) return;

            bool active = procedural.ShouldBeActiveInAnimationEditor(isPlayback);
            if (procedural.IsProceduralAnimationActive != active) procedural.SetProceduralAnimationActive(active);
        }

        /// <summary>
        /// Applies the animation editor activation rules to a set of components.
        /// </summary>
        public static void ApplyAnimationEditorState(IList<IProcedurallyAnimated> components, bool isPlayback)
        {
            if (components == null) return;
            for (int i = 0; i < components.Count; i++) components[i].ApplyAnimationEditorState(isPlayback);
        }

        /// <summary>
        /// Finds every procedural animation component on the object and its children, including inactive ones.
        /// </summary>
        public static IProcedurallyAnimated[] FindAll(GameObject root) => root == null ? System.Array.Empty<IProcedurallyAnimated>() : root.GetComponentsInChildren<IProcedurallyAnimated>(true);
    }
}

#endif
