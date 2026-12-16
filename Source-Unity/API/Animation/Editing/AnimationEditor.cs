#if (UNITY_STANDALONE || UNITY_EDITOR)

using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

using Unity.Mathematics;

using TMPro;

using Swole;
using Swole.UI;
using Swole.Animation;
using Swole.API.Unity.Animation.Curves;

#if BULKOUT_ENV
using RLD; // Paid Asset Integration https://assetstore.unity.com/packages/tools/modeling/runtime-level-design-52325
#endif

using static Swole.API.Unity.SwoleCurveEditor;
using static Swole.API.Unity.CustomEditorUtils;
using Swole.Script;

namespace Swole.API.Unity.Animation
{
    public class AnimationEditor : ExecutableBehaviourObject
    {

        public override int Priority => CustomAnimatorUpdater.ExecutionPriority; // Same as animators

        protected static int CompareKey(TimelineKeyframe a, TimelineKeyframe b) => Math.Sign(a.timelinePosition - b.timelinePosition);

        #region Input

        public bool CursorIsInTimeline
        {
            get
            {
                return timelineWindow.ContainerTransform.ContainsWorldPosition(timelineWindow.ScreenPositionToWorldPosition(CursorProxy.ScreenPosition));
            }
        }
        public bool CursorIsOnTimeline
        {
            get
            {
                GameObject obj = CursorProxy.FirstObjectUnderCursor;
                return (obj == timelineWindow.gameObject || obj == timelineWindow.ContainerTransform.gameObject); 
            }
        }
        public bool CursorIsOverTimelineObject
        {
            get
            {
                GameObject obj = CursorProxy.FirstObjectUnderCursor;
                if (obj != null)
                {
                    Transform tr = obj.transform;
                    return tr.IsChildOf(timelineWindow.transform) || tr.IsChildOf(timelineWindow.ContainerTransform);
                }

                return false;
            }
        }

        protected void InputStep()
        {

            if (InputProxy.Modding_PrimeActionKey)
            {
                if (InputProxy.Modding_UndoKeyDown)
                {
                    if (InputProxy.Modding_ModifyActionKey)
                    {
                        Redo();
                    } 
                    else
                    {
                        Undo();
                    }
                } 
                else if (InputProxy.Modding_SaveKeyDown)
                {
                    QuickSaveCurrentSession(); 
                }
            }

            if (InputProxy.Modding_SelectAllKeyDown)
            {
                if (CursorIsInTimeline) 
                {
                    if (SelectedKeyframeCount > 0) DeselectAllKeyframes(); else SelectAllKeyframes();
                }
            }
            if (InputProxy.CursorPrimaryButtonDown)
            {
                if (CursorIsOnTimeline) DeselectAllKeyframes();
            }
            if (InputProxy.Modding_DeleteKeyDown)
            {
                if (CursorIsOverTimelineObject) DeleteSelectedKeyframes();    
            }

            if (InputProxy.Modding_PrimeActionKey)
            {
                if (InputProxy.Modding_CopyKeyDown)
                {
                    if (CursorIsOverTimelineObject) CopyKeyframes();
                } 
                else if (InputProxy.Modding_PasteKeyDown && timelineWindow != null) 
                {
                    if (CursorIsOverTimelineObject) PasteKeyframes(timelineWindow.ScrubFrame); 
                }
            }
        }

        #endregion

        #region Undo System

        protected readonly ActionBasedUndoSystem undoSystem = new ActionBasedUndoSystem();
        protected int ignoreUndoHistoryRecording;
        public void IncrementIgnoreUndoHistoryRecording(int increment) => ignoreUndoHistoryRecording = Mathf.Max(0, ignoreUndoHistoryRecording + increment);
        public void RecordRevertibleAction(IRevertableAction revertable) 
        {
            if (ignoreUndoHistoryRecording > 0)
            {
                ignoreUndoHistoryRecording--;
                return;
            }

            undoSystem.AddHistory(revertable); 
#if UNITY_EDITOR
            Debug.Log($"Added undo history {undoSystem.Count}");
#endif
        }

        public void Undo() => undoSystem.Undo(); 
        public void Redo() => undoSystem.Redo();

        public void ClearUndoHistory() 
        {
            DiscardAnimationEditRecord();
            undoSystem.ClearHistory();
            RefreshUndoButtons();
        }

        public void RefreshUndoButtons()
        {
            if (undoButton != null)
            { 
                CustomEditorUtils.SetButtonInteractable(undoButton, undoSystem.HistoryPosition >= 0 && undoSystem.Count > 0); 
            }
            if (redoButton != null)
            {
                CustomEditorUtils.SetButtonInteractable(redoButton, undoSystem.HistoryPosition < undoSystem.Count - 1 && undoSystem.Count > 0);
            }
        }

        public struct UndoableImportAnimatable : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => false; 

            public AnimationEditor editor;
            public ImportedAnimatable animatable;
            public int importIndex;
            public int activeIndex;

            public UndoableImportAnimatable(AnimationEditor editor, int importIndex, int activeIndex, ImportedAnimatable animatable)
            {
                this.editor = editor;
                this.importIndex = importIndex;
                this.activeIndex = activeIndex;
                this.animatable = animatable;
                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;
                editor.AddAnimatable(animatable, importIndex, false, true);
                editor.SetActiveObject(activeIndex, true, true, true);
            }
            
            public void Revert()
            {
                if (editor == null) return;
                editor.RemoveAnimatable(animatable, false, false);
                editor.SetActiveObject(activeIndex, true, true, true);  
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() 
            {
                if (editor == null || animatable == null) return;
                animatable.index = -1;
                if (!editor.RemoveAnimatable(animatable, true)) animatable.Destroy(); 
                animatable = null;
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableRemoveAnimatable : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => false;

            public AnimationEditor editor;
            public ImportedAnimatable animatable;
            public int index;
            public int activeIndex;

            public UndoableRemoveAnimatable(AnimationEditor editor, int index, int activeIndex, ImportedAnimatable animatable)
            {
                this.editor = editor;
                this.index = index;
                this.activeIndex = activeIndex;
                this.animatable = animatable;

                undoState = false;
            }

            public void Perpetuate()
            {
                if (editor == null || animatable == null) return;
                animatable.index = -1;
                if (!editor.RemoveAnimatable(animatable, true, false)) animatable.Destroy();  
                animatable = null;
            }
            public void PerpetuateUndo()
            {
            }

            public void Reapply()
            {
                if (editor == null || animatable == null) return;
                animatable.index = -1;
                editor.RemoveAnimatable(animatable, false, false);
                editor.SetActiveObject(activeIndex, true, true, true);
            } 

            public void Revert()
            {
                if (editor == null || animatable == null) return;
                editor.AddAnimatable(animatable, index);
                editor.SetActiveObject(activeIndex, true, true, true);
            }
            
            public bool undoState;
            public bool GetUndoState() => undoState;

            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public struct UndoableCreateNewAnimationSource : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public ImportedAnimatable animatable;
            public AnimationSource source;
            public int sourceIndex;
            public int editIndex;

            public UndoableCreateNewAnimationSource(AnimationEditor editor, ImportedAnimatable animatable, AnimationSource source, int sourceIndex, int editIndex)
            {
                this.editor = editor;
                this.animatable = animatable;
                this.source = source;
                this.sourceIndex = sourceIndex;
                this.editIndex = editIndex;

                undoState = false;
            }

            public void Reapply()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                if (animatable != null)
                {
                    animatable.AddNewAnimationSource(editor, source, false, sourceIndex, false, true);
                    animatable.SetCurrentlyEditedSource(editor, editIndex, false);
                }
            }

            public void Revert()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                if (animatable != null)
                {
                    animatable.RemoveAnimationSource(editor, source, false);
                    animatable.SetCurrentlyEditedSource(editor, editIndex, false);
                }
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() 
            {
                if (source == null) return;

                source.Destroy();
                source = null;
            }
            
            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableRemoveAnimationSource : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public ImportedAnimatable animatable;
            public AnimationSource source;
            public int sourceIndex;
            public int editIndex;

            public UndoableRemoveAnimationSource(AnimationEditor editor, ImportedAnimatable animatable, AnimationSource source, int sourceIndex, int editIndex)
            {
                this.editor = editor;
                this.animatable = animatable;
                this.source = source;
                this.sourceIndex = sourceIndex;
                this.editIndex = editIndex;

                undoState = false;
            }

            public void Reapply()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                if (animatable != null)
                {
                    animatable.RemoveAnimationSource(editor, source, false);
                    animatable.SetCurrentlyEditedSource(editor, editIndex, false);
                }
            }
            
            public void Revert()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                if (animatable != null)
                {
                    animatable.AddNewAnimationSource(editor, source, false, sourceIndex, false, true);
                    animatable.SetCurrentlyEditedSource(editor, editIndex, false);
                }
            }

            public void Perpetuate() 
            {
                if (source == null) return;

                source.Destroy();
                source = null;
            }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public struct UndoableSwapAnimationSourceIndex : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => false;

            public AnimationEditor editor;
            public int animatableIndex, oldSourceIndex, newSourceIndex;

            public UndoableSwapAnimationSourceIndex(AnimationEditor editor, int animatableIndex, int oldSourceindex, int newSourceIndex)
            {
                this.editor = editor;
                this.animatableIndex = animatableIndex;
                this.oldSourceIndex = oldSourceindex;
                this.newSourceIndex = newSourceIndex; 

                undoState = false; 
            }

            public void Reapply()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;
                 
                var obj = sesh.GetAnimatable(animatableIndex);
                if (obj != null && obj.animationBank != null)
                {
                    var source = obj.animationBank[oldSourceIndex];
                    obj.RepositionSource(editor, source, newSourceIndex, false); 
                }

                editor.RefreshAnimatableListUI();
            }

            public void Revert()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                var obj = sesh.GetAnimatable(animatableIndex);
                if (obj != null && obj.animationBank != null)
                {
                    var source = obj.animationBank[newSourceIndex];
                    obj.RepositionSource(editor, source, oldSourceIndex, false); 
                }
                
                editor.RefreshAnimatableListUI();
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public struct UndoableStartEditingCurve : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public EditableAnimationCurve curve;

            public UndoableStartEditingCurve(AnimationEditor editor, EditableAnimationCurve curve)
            {
                this.editor = editor;
                this.curve = curve;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;
                editor.StartEditingCurve(curve, false, false);
            }

            public void Revert()
            {
                if (editor == null) return;
                editor.StopEditingCurve(false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableStopEditingCurve : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => false;

            public AnimationEditor editor;
            public EditableAnimationCurve curve;

            public UndoableStopEditingCurve(AnimationEditor editor, EditableAnimationCurve curve)
            {
                this.editor = editor;
                this.curve = curve;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;
                editor.StopEditingCurve(false);
            }
            
            public void Revert()
            {
                if (editor == null) return;
                editor.StartEditingCurve(curve, false, false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public struct PoseTransformState
        {
            public Transform transform;
            public TransformState state;
        }
        public struct TransformCurveEditState
        {
            public string transformName;
            public TransformCurve.StateData state;
        }
        public struct RawTransformCurveEditState
        {
            public TransformCurve curve;
            public TransformCurve.StateData state;
        }
        public struct TransformLinearCurveEditState
        {
            public string transformName;
            public TransformLinearCurve.StateData state;
        }
        public struct RawTransformLinearCurveEditState
        {
            public TransformLinearCurve curve;
            public TransformLinearCurve.StateData state;
        }

        public struct PropertyCurveEditState
        {
            public string propertyName;
            public PropertyCurve.StateData state;
        }
        public struct RawPropertyCurveEditState
        {
            public PropertyCurve curve;
            public PropertyCurve.StateData state;
        }
        public struct PropertyLinearCurveEditState
        {
            public string propertyName;
            public PropertyLinearCurve.StateData state;
        }
        public struct RawPropertyLinearCurveEditState
        {
            public PropertyLinearCurve curve;
            public PropertyLinearCurve.StateData state;
        }

        public struct RawCurveEditState
        {
            public EditableAnimationCurve curve;
            public AnimationCurveEditor.State state;
        }

        public struct AnimationEventEditState
        {
            public CustomAnimation.Event instance;
            public CustomAnimation.Event.Serialized state;
        }

        public class UndoableEditAnimationSourceData : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public ImportedAnimatable animatable;
            public AnimationSource source;

            public float originalPlaybackPosition;
            public float playbackPosition;

            #region Original States

            private List<PoseTransformState> originalPose;

            public void SetOriginalPoseTransformState(Transform transform)
            {
                if (transform == null) return;

                if (originalPose == null) originalPose = new List<PoseTransformState>();

                for (int a = 0; a < originalPose.Count; a++)
                {
                    var state_ = originalPose[a];
                    if (state_.transform == transform) return; // exit if the original transform data has already been set
                }

                originalPose.Add(new PoseTransformState() { transform = transform, state = new TransformState(transform, false) });
            }

            public struct CurveStructure
            {
                public TransformCurve[] transformCurves;
                public TransformLinearCurve[] transformLinearCurves;
                public PropertyCurve[] propertyCurves;
                public PropertyLinearCurve[] propertyLinearCurves;
                public CustomAnimation.CurveInfoPair[] transformAnimationCurves;
                public CustomAnimation.CurveInfoPair[] propertyAnimationCurves;
                public string[] propertyCurveNames;
                public string[] propertyLinearCurveNames;

                private static T[] CloneArray<T>(T[] array) => array == null ? null : (T[])array.Clone();

                public static CurveStructure Capture(CustomAnimation animation)
                {
                    if (animation == null) return default;
                    return new CurveStructure()
                    {
                        transformCurves = CloneArray(animation.transformCurves),
                        transformLinearCurves = CloneArray(animation.transformLinearCurves),
                        propertyCurves = CloneArray(animation.propertyCurves),
                        propertyLinearCurves = CloneArray(animation.propertyLinearCurves),
                        transformAnimationCurves = CloneArray(animation.transformAnimationCurves),
                        propertyAnimationCurves = CloneArray(animation.propertyAnimationCurves),
                        propertyCurveNames = animation.propertyCurves == null ? null : Array.ConvertAll(animation.propertyCurves, c => c?.name),
                        propertyLinearCurveNames = animation.propertyLinearCurves == null ? null : Array.ConvertAll(animation.propertyLinearCurves, c => c?.name)
                    };
                }

                public void ApplyTo(CustomAnimation animation)
                {
                    if (animation == null) return;
                    animation.transformCurves = CloneArray(transformCurves);
                    animation.transformLinearCurves = CloneArray(transformLinearCurves);
                    animation.propertyCurves = CloneArray(propertyCurves);
                    animation.propertyLinearCurves = CloneArray(propertyLinearCurves);
                    animation.transformAnimationCurves = CloneArray(transformAnimationCurves);
                    animation.propertyAnimationCurves = CloneArray(propertyAnimationCurves);
                    if (animation.propertyCurves != null && propertyCurveNames != null && propertyCurveNames.Length == animation.propertyCurves.Length)
                    {
                        for (int a = 0; a < propertyCurveNames.Length; a++) if (animation.propertyCurves[a] != null) animation.propertyCurves[a].name = propertyCurveNames[a];
                    }
                    if (animation.propertyLinearCurves != null && propertyLinearCurveNames != null && propertyLinearCurveNames.Length == animation.propertyLinearCurves.Length)
                    {
                        for (int a = 0; a < propertyLinearCurveNames.Length; a++) if (animation.propertyLinearCurves[a] != null) animation.propertyLinearCurves[a].name = propertyLinearCurveNames[a];
                    }
                }
            }

            private bool hasOriginalCurveStructure;
            private CurveStructure originalCurveStructure;
            /// <summary>
            /// Records which curves exist in the animation so that curve creation/removal can be undone. Pass a structure captured earlier if curves were already added before the record began.
            /// </summary>
            public void SetOriginalCurveStructure(CurveStructure? structure = null)
            {
                if (hasOriginalCurveStructure) return;
                if (source == null || source.rawAnimation == null) return;

                originalCurveStructure = structure.HasValue ? structure.Value : CurveStructure.Capture(source.rawAnimation);
                hasOriginalCurveStructure = true;
            }

            private CustomAnimation.Event[] originalEvents;
            public void SetOriginalEvents(CustomAnimation.Event[] events)
            {
                if (originalEvents != null) return;

                originalEvents = events;
            }
            private List<AnimationEventEditState> eventOriginalStates;
            public void SetOriginalEventState(CustomAnimation.Event event_)
            {
                if (event_ == null) return;

                if (eventOriginalStates == null) eventOriginalStates = new List<AnimationEventEditState>();

                for (int a = 0; a < eventOriginalStates.Count; a++)
                {
                    var state_ = eventOriginalStates[a];
                    if ((ReferenceEquals(state_.instance, event_) || state_.instance.CachedId == event_.CachedId)) return; 
                }

                eventOriginalStates.Add(new AnimationEventEditState() { instance = event_, state = event_.State });
            }

            private List<RawCurveEditState> rawCurveOriginalStates;

            public void SetOriginalRawCurveState(EditableAnimationCurve curve)
            {
                if (curve == null) return;

                if (rawCurveOriginalStates == null) rawCurveOriginalStates = new List<RawCurveEditState>();

                for (int a = 0; a < rawCurveOriginalStates.Count; a++)
                {
                    var state_ = rawCurveOriginalStates[a];
                    if (ReferenceEquals(state_.curve, curve)) return;
                }

                rawCurveOriginalStates.Add(new RawCurveEditState() { curve = curve, state = curve.State });
            }

            private List<RawTransformCurveEditState> rawTransformCurveOriginalStates;
            private List<RawPropertyCurveEditState> rawPropertyCurveOriginalStates;

            public void SetOriginalRawTransformCurveState(TransformCurve curve)
            {
                if (curve == null) return;
                
                if (rawTransformCurveOriginalStates == null) rawTransformCurveOriginalStates = new List<RawTransformCurveEditState>();              

                for (int a = 0; a < rawTransformCurveOriginalStates.Count; a++)
                {
                    var state_ = rawTransformCurveOriginalStates[a];
                    if (ReferenceEquals(state_.curve, curve)) return;
                }

                rawTransformCurveOriginalStates.Add(new RawTransformCurveEditState() { curve = curve, state = curve.State });
            }
            public void SetOriginalRawPropertyCurveState(PropertyCurve curve)
            {
                if (curve == null) return;
                
                if (rawPropertyCurveOriginalStates == null) rawPropertyCurveOriginalStates = new List<RawPropertyCurveEditState>();          

                for (int a = 0; a < rawPropertyCurveOriginalStates.Count; a++)
                {
                    var state_ = rawPropertyCurveOriginalStates[a];
                    if (ReferenceEquals(state_.curve, curve)) return;
                }

                rawPropertyCurveOriginalStates.Add(new RawPropertyCurveEditState() { curve = curve, state = curve.State });
            }

            private List<RawTransformLinearCurveEditState> rawTransformLinearCurveOriginalStates;
            private List<RawPropertyLinearCurveEditState> rawPropertyLinearCurveOriginalStates;

            public void SetOriginalRawTransformLinearCurveState(TransformLinearCurve curve)
            {
                if (curve == null) return;

                if (rawTransformLinearCurveOriginalStates == null) rawTransformLinearCurveOriginalStates = new List<RawTransformLinearCurveEditState>();

                for (int a = 0; a < rawTransformLinearCurveOriginalStates.Count; a++)
                {
                    var state_ = rawTransformLinearCurveOriginalStates[a];
                    if (ReferenceEquals(state_.curve, curve)) return;
                }

                rawTransformLinearCurveOriginalStates.Add(new RawTransformLinearCurveEditState() { curve = curve, state = curve.State });
            }
            public void SetOriginalRawPropertyLinearCurveState(PropertyLinearCurve curve)
            {
                if (curve == null) return;

                if (rawPropertyLinearCurveOriginalStates == null) rawPropertyLinearCurveOriginalStates = new List<RawPropertyLinearCurveEditState>();

                for (int a = 0; a < rawPropertyLinearCurveOriginalStates.Count; a++)
                {
                    var state_ = rawPropertyLinearCurveOriginalStates[a];
                    if (ReferenceEquals(state_.curve, curve)) return;
                }

                rawPropertyLinearCurveOriginalStates.Add(new RawPropertyLinearCurveEditState() { curve = curve, state = curve.State });
            }

            private List<TransformCurveEditState> transformCurveMainOriginalStates;
            private List<TransformCurveEditState> transformCurveBaseOriginalStates;

            private List<PropertyCurveEditState> propertyCurveMainOriginalStates;
            private List<PropertyCurveEditState> propertyCurveBaseOriginalStates;

            private List<TransformLinearCurveEditState> transformLinearCurveMainOriginalStates;
            private List<TransformLinearCurveEditState> transformLinearCurveBaseOriginalStates;

            private List<PropertyLinearCurveEditState> propertyLinearCurveMainOriginalStates;
            private List<PropertyLinearCurveEditState> propertyLinearCurveBaseOriginalStates;

            public void SetOriginalTransformCurveState(TransformCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<TransformCurveEditState> list; 
                if (isBaseCurve)
                {
                    if (transformCurveBaseOriginalStates == null) transformCurveBaseOriginalStates = new List<TransformCurveEditState>();
                    list = transformCurveBaseOriginalStates;
                }
                else
                {
                    if (transformCurveMainOriginalStates == null) transformCurveMainOriginalStates = new List<TransformCurveEditState>();
                    list = transformCurveMainOriginalStates;
                }

                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.transformName == curve.TransformName) return;
                }
                
                list.Add(new TransformCurveEditState() { transformName = curve.TransformName, state = curve.State });
            }
            public void SetOriginalPropertyCurveState(PropertyCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<PropertyCurveEditState> list;
                if (isBaseCurve)
                {
                    if (propertyCurveBaseOriginalStates == null) propertyCurveBaseOriginalStates = new List<PropertyCurveEditState>();
                    list = propertyCurveBaseOriginalStates;
                }
                else
                {
                    if (propertyCurveMainOriginalStates == null) propertyCurveMainOriginalStates = new List<PropertyCurveEditState>();
                    list = propertyCurveMainOriginalStates;
                }

                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.propertyName == curve.PropertyString) return;
                }
                
                list.Add(new PropertyCurveEditState() { propertyName = curve.PropertyString, state = curve.State });
            }

            public void SetOriginalTransformLinearCurveState(TransformLinearCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<TransformLinearCurveEditState> list;
                if (isBaseCurve)
                {
                    if (transformLinearCurveBaseOriginalStates == null) transformLinearCurveBaseOriginalStates = new List<TransformLinearCurveEditState>();
                    list = transformLinearCurveBaseOriginalStates;
                }
                else
                {
                    if (transformCurveMainOriginalStates == null) transformLinearCurveMainOriginalStates = new List<TransformLinearCurveEditState>();
                    list = transformLinearCurveMainOriginalStates;
                }

                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.transformName == curve.TransformName) return;
                }
                
                list.Add(new TransformLinearCurveEditState() { transformName = curve.TransformName, state = curve.State });
            }
            public void SetOriginalPropertyLinearCurveState(PropertyLinearCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<PropertyLinearCurveEditState> list;
                if (isBaseCurve)
                {
                    if (propertyLinearCurveBaseOriginalStates == null) propertyLinearCurveBaseOriginalStates = new List<PropertyLinearCurveEditState>();
                    list = propertyLinearCurveBaseOriginalStates;
                }
                else
                {
                    if (propertyLinearCurveMainOriginalStates == null) propertyLinearCurveMainOriginalStates = new List<PropertyLinearCurveEditState>();
                    list = propertyLinearCurveMainOriginalStates;
                }

                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.propertyName == curve.PropertyString) return;
                }

                list.Add(new PropertyLinearCurveEditState() { propertyName = curve.PropertyString, state = curve.State });
            }

            #endregion

            #region New States

            private List<PoseTransformState> newPose;

            public void RecordPoseTransformState(Transform transform)
            {
                if (transform == null) return;

                if (newPose == null) newPose = new List<PoseTransformState>();

                var state = new PoseTransformState() { transform = transform, state = new TransformState(transform, false) };

                bool flag = true;
                for (int a = 0; a < newPose.Count; a++)
                {
                    var state_ = newPose[a];
                    if (state_.transform == state.transform)
                    {
                        newPose[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) newPose.Add(state); 
            }

            private bool hasNewCurveStructure;
            private CurveStructure newCurveStructure;
            public void RecordCurveStructure()
            {
                if (!hasOriginalCurveStructure || source == null || source.rawAnimation == null) return;

                newCurveStructure = CurveStructure.Capture(source.rawAnimation);
                hasNewCurveStructure = true;
            }

            private CustomAnimation.Event[] editedEvents;
            public void SetEditedEvents(CustomAnimation.Event[] events)
            {
                editedEvents = events;
            }
            private List<AnimationEventEditState> eventEditStates;
            public void RecordEventStateEdit(CustomAnimation.Event event_)
            {
                if (event_ == null) return;

                if (eventEditStates == null) eventEditStates = new List<AnimationEventEditState>();

                var state = new AnimationEventEditState() { instance = event_, state = event_.State };

                bool flag = true;
                for (int a = 0; a < eventEditStates.Count; a++)
                {
                    var state_ = eventEditStates[a];
                    if (ReferenceEquals(state_.instance, event_) || state_.instance.CachedId == event_.CachedId)
                    {
                        eventEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) eventEditStates.Add(state);
            }

            private List<RawCurveEditState> rawCurveEditStates;

            public void RecordRawCurveEdit(EditableAnimationCurve curve)
            {
                if (curve == null) return;

                if (rawCurveEditStates == null) rawCurveEditStates = new List<RawCurveEditState>();

                var state = new RawCurveEditState() { curve = curve, state = curve.State };

                bool flag = true;
                for (int a = 0; a < rawCurveEditStates.Count; a++)
                {
                    var state_ = rawCurveEditStates[a];
                    if (ReferenceEquals(state_.curve, curve))
                    {
                        rawCurveEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) rawCurveEditStates.Add(state);
            }

            private List<RawTransformCurveEditState> rawTransformCurveEditStates;
            private List<RawPropertyCurveEditState> rawPropertyCurveEditStates; 

            public void RecordRawTransformCurveEdit(TransformCurve curve)
            {
                if (curve == null) return;

                if (rawTransformCurveEditStates == null) rawTransformCurveEditStates = new List<RawTransformCurveEditState>();

                var state = new RawTransformCurveEditState() { curve = curve, state = curve.State };

                bool flag = true;
                for (int a = 0; a < rawTransformCurveEditStates.Count; a++)
                {
                    var state_ = rawTransformCurveEditStates[a];
                    if (ReferenceEquals(state_.curve, curve))
                    {
                        rawTransformCurveEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) rawTransformCurveEditStates.Add(state);
            }
            public void RecordRawPropertyCurveEdit(PropertyCurve curve)
            {
                if (curve == null) return;

                if (rawPropertyCurveEditStates == null) rawPropertyCurveEditStates = new List<RawPropertyCurveEditState>();

                var state = new RawPropertyCurveEditState() { curve = curve, state = curve.State };

                bool flag = true;
                for (int a = 0; a < rawPropertyCurveEditStates.Count; a++)
                {
                    var state_ = rawPropertyCurveEditStates[a];
                    if (ReferenceEquals(state_.curve, curve))
                    {
                        rawPropertyCurveEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) rawPropertyCurveEditStates.Add(state);
            }

            private List<RawTransformLinearCurveEditState> rawTransformLinearCurveEditStates;
            private List<RawPropertyLinearCurveEditState> rawPropertyLinearCurveEditStates;

            public void RecordRawTransformLinearCurveEdit(TransformLinearCurve curve)
            {
                if (curve == null) return;

                if (rawTransformLinearCurveEditStates == null) rawTransformLinearCurveEditStates = new List<RawTransformLinearCurveEditState>();

                var state = new RawTransformLinearCurveEditState() { curve = curve, state = curve.State };

                bool flag = true;
                for (int a = 0; a < rawTransformLinearCurveEditStates.Count; a++)
                {
                    var state_ = rawTransformLinearCurveEditStates[a];
                    if (ReferenceEquals(state_.curve, curve))
                    {
                        rawTransformLinearCurveEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) rawTransformLinearCurveEditStates.Add(state);
            }
            public void RecordRawPropertyLinearCurveEdit(PropertyLinearCurve curve)
            {
                if (curve == null) return;

                if (rawPropertyLinearCurveEditStates == null) rawPropertyLinearCurveEditStates = new List<RawPropertyLinearCurveEditState>();

                var state = new RawPropertyLinearCurveEditState() { curve = curve, state = curve.State };

                bool flag = true;
                for (int a = 0; a < rawPropertyLinearCurveEditStates.Count; a++)
                {
                    var state_ = rawPropertyLinearCurveEditStates[a];
                    if (ReferenceEquals(state_.curve, curve))
                    {
                        rawPropertyLinearCurveEditStates[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) rawPropertyLinearCurveEditStates.Add(state);
            }

            private List<TransformCurveEditState> transformCurveMainEditStates;
            private List<TransformCurveEditState> transformCurveBaseEditStates;

            private List<PropertyCurveEditState> propertyCurveMainEditStates;
            private List<PropertyCurveEditState> propertyCurveBaseEditStates;

            private List<TransformLinearCurveEditState> transformLinearCurveMainEditStates;
            private List<TransformLinearCurveEditState> transformLinearCurveBaseEditStates;

            private List<PropertyLinearCurveEditState> propertyLinearCurveMainEditStates;
            private List<PropertyLinearCurveEditState> propertyLinearCurveBaseEditStates;

            public void RecordTransformCurveEdit(TransformCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<TransformCurveEditState> list;
                if (isBaseCurve)
                {
                    if (transformCurveBaseEditStates == null) transformCurveBaseEditStates = new List<TransformCurveEditState>();
                    list = transformCurveBaseEditStates;
                }
                else
                {
                    if (transformCurveMainEditStates == null) transformCurveMainEditStates = new List<TransformCurveEditState>();
                    list = transformCurveMainEditStates;
                }

                var state = new TransformCurveEditState() { transformName = curve.TransformName, state = curve.State };  

                bool flag = true;
                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.transformName == state.transformName)
                    {
                        list[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) list.Add(state);
            }
            public void RecordPropertyCurveEdit(PropertyCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<PropertyCurveEditState> list;
                if (isBaseCurve)
                {
                    if (propertyCurveBaseEditStates == null) propertyCurveBaseEditStates = new List<PropertyCurveEditState>();
                    list = propertyCurveBaseEditStates;
                }
                else
                {
                    if (propertyCurveMainEditStates == null) propertyCurveMainEditStates = new List<PropertyCurveEditState>();
                    list = propertyCurveMainEditStates;
                }

                var state = new PropertyCurveEditState() { propertyName = curve.PropertyString, state = curve.State };

                bool flag = true;
                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.propertyName == state.propertyName)
                    {
                        list[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) list.Add(state);
            }

            public void RecordTransformLinearCurveEdit(TransformLinearCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<TransformLinearCurveEditState> list;
                if (isBaseCurve)
                {
                    if (transformLinearCurveBaseEditStates == null) transformLinearCurveBaseEditStates = new List<TransformLinearCurveEditState>();
                    list = transformLinearCurveBaseEditStates;
                }
                else
                {
                    if (transformCurveMainEditStates == null) transformLinearCurveMainEditStates = new List<TransformLinearCurveEditState>();
                    list = transformLinearCurveMainEditStates;
                }

                var state = new TransformLinearCurveEditState() { transformName = curve.TransformName, state = curve.State };

                bool flag = true;
                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.transformName == state.transformName)
                    {
                        list[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) list.Add(state);
            }
            public void RecordPropertyLinearCurveEdit(PropertyLinearCurve curve, bool isBaseCurve)
            {
                if (curve == null) return;

                List<PropertyLinearCurveEditState> list;
                if (isBaseCurve)
                {
                    if (propertyLinearCurveBaseEditStates == null) propertyLinearCurveBaseEditStates = new List<PropertyLinearCurveEditState>();
                    list = propertyLinearCurveBaseEditStates;
                }
                else
                {
                    if (propertyLinearCurveMainEditStates == null) propertyLinearCurveMainEditStates = new List<PropertyLinearCurveEditState>();
                    list = propertyLinearCurveMainEditStates;
                }

                var state = new PropertyLinearCurveEditState() { propertyName = curve.PropertyString, state = curve.State };

                bool flag = true;
                for (int a = 0; a < list.Count; a++)
                {
                    var state_ = list[a];
                    if (state_.propertyName == state.propertyName)
                    {
                        list[a] = state;
                        flag = false;
                        break;
                    }
                }

                if (flag) list.Add(state);
            }

            #endregion

            public UndoableEditAnimationSourceData(AnimationEditor editor, ImportedAnimatable animatable, AnimationSource source)
            {
                this.editor = editor;
                this.animatable = animatable;
                this.source = source;

                this.originalPlaybackPosition = this.playbackPosition = editor.PlaybackPosition;
                
                undoState = false; 
            }

            public void Reapply()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                editor.PlaybackPosition = playbackPosition;

                editor.nextRecordStepDelay = 2;
                if (newPose != null)
                {
                    foreach (var p in newPose) if (p.transform != null) p.state.Apply(p.transform, false);
                }

                if (source != null && source.rawAnimation != null)
                {
                    if (hasNewCurveStructure) newCurveStructure.ApplyTo(source.rawAnimation);

                    if (editedEvents != null)
                    {
                        //if (editor.animationEventsWindow != null) editor.animationEventsWindow.gameObject.SetActive(false);
                        //if (editor.animationEventEditWindow != null) editor.animationEventEditWindow.gameObject.SetActive(false);

                        source.rawAnimation.events = editedEvents;
                    }
                    if (eventEditStates != null)
                    {
                        //if (editor.animationEventsWindow != null) editor.animationEventsWindow.gameObject.SetActive(false);
                        //if (editor.animationEventEditWindow != null) editor.animationEventEditWindow.gameObject.SetActive(false);

                        foreach (var s in eventEditStates)
                        {
                            if (s.instance != null) s.instance.SetStateForThisAndOriginals(s.state); 
                        }
                    }

                    if (rawCurveEditStates != null)
                    {
                        foreach (var s in rawCurveEditStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (rawTransformCurveEditStates != null)
                    {
                        foreach (var s in rawTransformCurveEditStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }
                    if (rawPropertyCurveEditStates != null)
                    {
                        foreach (var s in rawPropertyCurveEditStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (rawTransformLinearCurveEditStates != null)
                    {
                        foreach (var s in rawTransformLinearCurveEditStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }
                    if (rawPropertyLinearCurveEditStates != null)
                    {
                        foreach (var s in rawPropertyLinearCurveEditStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (transformCurveMainEditStates != null)
                    {
                        foreach (var s in transformCurveMainEditStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is TransformCurve tc) tc.State = s.state;
                            }
                        }
                    }
                    if (transformCurveBaseEditStates != null)
                    {
                        foreach (var s in transformCurveBaseEditStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is TransformCurve tc) tc.State = s.state; 
                            }
                        }
                    }
                    if (transformLinearCurveMainEditStates != null)
                    {
                        foreach (var s in transformLinearCurveMainEditStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is TransformLinearCurve tc) tc.State = s.state;
                            }
                        }
                    }
                    if (transformLinearCurveBaseEditStates != null)
                    {
                        foreach (var s in transformLinearCurveBaseEditStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is TransformLinearCurve tc) tc.State = s.state;
                            }
                        }
                    }

                    if (propertyCurveMainEditStates != null)
                    {
                        foreach (var s in propertyCurveMainEditStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is PropertyCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyCurveBaseEditStates != null)
                    {
                        foreach (var s in propertyCurveBaseEditStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is PropertyCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyLinearCurveMainEditStates != null)
                    {
                        foreach (var s in propertyLinearCurveMainEditStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is PropertyLinearCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyLinearCurveBaseEditStates != null)
                    {
                        foreach (var s in propertyLinearCurveBaseEditStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is PropertyLinearCurve pc) pc.State = s.state;
                            }
                        }
                    }
                }

                if (animatable != null && source != null) animatable.SetCurrentlyEditedSource(editor, source.index, false);

                editor.RefreshIKControllerActivation(true);
                editor.ForceApplyTransformStateChanges(3);
                
                editor.RefreshTimeline();
            }

            public void Revert()
            {
                var sesh = editor.CurrentSession;
                if (sesh == null) return;

                editor.PlaybackPosition = originalPlaybackPosition;

                editor.nextRecordStepDelay = 2;
                if (originalPose != null)
                {
                    foreach (var p in originalPose) if (p.transform != null) p.state.Apply(p.transform, false);
                }

                if (source != null && source.rawAnimation != null)
                {
                    if (hasOriginalCurveStructure) originalCurveStructure.ApplyTo(source.rawAnimation);

                    if (originalEvents != null)
                    {
                        //if (editor.animationEventsWindow != null) editor.animationEventsWindow.gameObject.SetActive(false); 
                        //if (editor.animationEventEditWindow != null) editor.animationEventEditWindow.gameObject.SetActive(false);

                        source.rawAnimation.events = originalEvents;
                    }
                    if (eventOriginalStates != null)
                    {
                        //if (editor.animationEventsWindow != null) editor.animationEventsWindow.gameObject.SetActive(false);
                        //if (editor.animationEventEditWindow != null) editor.animationEventEditWindow.gameObject.SetActive(false);

                        foreach (var s in eventOriginalStates)
                        {
                            if (s.instance != null) s.instance.SetStateForThisAndOriginals(s.state);
                        }
                    }

                    if (rawCurveOriginalStates != null)
                    {
                        foreach (var s in rawCurveOriginalStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (rawTransformCurveOriginalStates != null)
                    {
                        foreach (var s in rawTransformCurveOriginalStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }
                    if (rawPropertyCurveOriginalStates != null)
                    {
                        foreach (var s in rawPropertyCurveOriginalStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (rawTransformLinearCurveOriginalStates != null)
                    {
                        foreach (var s in rawTransformLinearCurveOriginalStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }
                    if (rawPropertyLinearCurveOriginalStates != null)
                    {
                        foreach (var s in rawPropertyLinearCurveOriginalStates)
                        {
                            if (s.curve != null) s.curve.State = s.state;
                        }
                    }

                    if (transformCurveMainOriginalStates != null)
                    {
                        foreach (var s in transformCurveMainOriginalStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is TransformCurve tc) tc.State = s.state;
                            }
                        }
                    }
                    if (transformCurveBaseOriginalStates != null)
                    {
                        foreach (var s in transformCurveBaseOriginalStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is TransformCurve tc) tc.State = s.state;
                            }
                        }
                    }
                    if (transformLinearCurveMainOriginalStates != null)
                    {
                        foreach (var s in transformLinearCurveMainOriginalStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is TransformLinearCurve tc) tc.State = s.state;
                            }
                        }
                    }
                    if (transformLinearCurveBaseOriginalStates != null)
                    {
                        foreach (var s in transformLinearCurveBaseOriginalStates)
                        {
                            if (source.rawAnimation.TryGetTransformCurves(s.transformName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is TransformLinearCurve tc) tc.State = s.state;
                            }
                        }
                    }

                    if (propertyCurveMainOriginalStates != null)
                    {
                        foreach (var s in propertyCurveMainOriginalStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is PropertyCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyCurveBaseOriginalStates != null)
                    {
                        foreach (var s in propertyCurveBaseOriginalStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is PropertyCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyLinearCurveMainOriginalStates != null)
                    {
                        foreach (var s in propertyLinearCurveMainOriginalStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out var mainCurve, out var _))
                            {
                                if (mainCurve is PropertyLinearCurve pc) pc.State = s.state;
                            }
                        }
                    }
                    if (propertyLinearCurveBaseOriginalStates != null)
                    {
                        foreach (var s in propertyLinearCurveBaseOriginalStates)
                        {
                            if (source.rawAnimation.TryGetPropertyCurves(s.propertyName, out _, out _, out _, out var baseCurve))
                            {
                                if (baseCurve is PropertyLinearCurve pc) pc.State = s.state; 
                            }
                        }
                    }
                }

                if (animatable != null && source != null) animatable.SetCurrentlyEditedSource(editor, source.index, false);

                editor.RefreshIKControllerActivation(true);
                editor.ForceApplyTransformStateChanges(3);

                editor.RefreshTimeline();
            }
            
            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        private UndoableEditAnimationSourceData animationEditRecord;
        public UndoableEditAnimationSourceData BeginNewAnimationEditRecord()
        {
            if (animationEditRecord != null) CommitAnimationEditRecord();

            animationEditRecord = BeginNewAnimationEditRecord(ActiveAnimatable, CurrentSource);
            return animationEditRecord;
        }
        public UndoableEditAnimationSourceData BeginNewAnimationEditRecord(ImportedAnimatable animatable, AnimationSource animationSource)
        {
            if (animatable == null || animationSource == null) return null;

            return new UndoableEditAnimationSourceData(this, animatable, animationSource);  
        }
        [Tooltip("The current animation edit record, if there is one.")]
        public UndoableEditAnimationSourceData CurrentAnimationEditRecord => animationEditRecord;

        [Tooltip("Refers to the current animation edit record, or creates a new one if it doesn't exist.")]
        public UndoableEditAnimationSourceData AnimationEditRecord
        {
            get
            {
                if (animationEditRecord == null) BeginNewAnimationEditRecord();
                return animationEditRecord;
            }
        }
        public void CommitAnimationEditRecord()
        {
            CommitAnimationEditRecord(animationEditRecord);
            animationEditRecord = null;
        }
        public void CommitAnimationEditRecord(UndoableEditAnimationSourceData editRecord)
        {
            if (editRecord == null) return;

            editRecord.playbackPosition = PlaybackPosition;
            RecordRevertibleAction(editRecord);
        }
        public void DiscardAnimationEditRecord()
        {
            animationEditRecord = null;
        }

        public struct UndoableSetPlaybackPosition : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;

            public int animatableIndex;
            public int sourceIndex;

            public float previousPlaybackPosition;
            public float newPlaybackPosition;

            public UndoableSetPlaybackPosition(AnimationEditor editor, int animatableIndex, int sourceIndex, float previousPlaybackPosition, float newPlaybackPosition)
            {
                this.editor = editor;
                this.animatableIndex = animatableIndex;
                this.sourceIndex = sourceIndex;

                this.previousPlaybackPosition = previousPlaybackPosition;
                this.newPlaybackPosition = newPlaybackPosition; 

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                if (editor.IsPlayingEntirety) editor.Stop(false);  
                editor.SetActiveObject(animatableIndex, true, true, false);
                var activeObj = editor.ActiveAnimatable;
                if (activeObj != null)
                {
                    activeObj.SetCurrentlyEditedSource(editor, sourceIndex, false);
                    editor.PlaySnapshotUnclamped(newPlaybackPosition, 0, false);
                }
            }

            public void Revert()
            {
                if (editor == null) return;

                if (editor.IsPlayingEntirety) editor.Stop(false);
                editor.SetActiveObject(animatableIndex, true, true, false); 
                var activeObj = editor.ActiveAnimatable;
                if (activeObj != null)
                {
                    activeObj.SetCurrentlyEditedSource(editor, sourceIndex, false); 
                    editor.PlaySnapshotUnclamped(previousPlaybackPosition, 0, false);
                }
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        #endregion

        [Serializable]
        public enum EditMode
        {
            GLOBAL_TIME, ALL_KEYS, ALL_BONE_KEYS, ALL_PROPERTY_KEYS, SELECTED_BONE_KEYS, BONE_KEYS, BONE_CURVES, PROPERTY_CURVES, ANIMATION_EVENTS
        }

        [Header("Runtime"), SerializeField]
        protected EditMode editMode;
        public struct UndoableSetEditMode : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public EditMode prevEditMode, editMode;

            public UndoableSetEditMode(AnimationEditor editor, EditMode prevEditMode, EditMode editMode)
            {
                this.editor = editor;
                this.prevEditMode = prevEditMode;
                this.editMode = editMode;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetEditMode(editMode, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                editor.SetEditMode(prevEditMode, false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo()
            {
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public void SetEditMode(EditMode mode) => SetEditMode(mode, true);
        public void SetEditMode(EditMode mode, bool undoable)
        {
            undoable = false; // no reason for the ability to undo setting the edit mode at the moment

            var prevEditMode = editMode;
            editMode = mode;
            switch (editMode)
            {
                case EditMode.GLOBAL_TIME:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(false);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(false);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false);
                    break;

                case EditMode.ALL_KEYS:
                case EditMode.ALL_BONE_KEYS:
                case EditMode.ALL_PROPERTY_KEYS:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(false);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(false);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false); 
                    break;

                case EditMode.SELECTED_BONE_KEYS:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(false);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(true);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false);
                    break;

                case EditMode.BONE_KEYS:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(true);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(true);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false);
                    break;

                case EditMode.BONE_CURVES:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(true);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(false);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(true);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false);
                    break;

                case EditMode.PROPERTY_CURVES:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(false);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(false);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(true);
                    break;

                case EditMode.ANIMATION_EVENTS:
                    if (timelineWindow != null) timelineWindow.SetRenderFrameMarkers(true);
                    if (boneDropdownListRoot != null) boneDropdownListRoot.gameObject.SetActive(false);
                    if (boneGroupDropdownListRoot != null) boneGroupDropdownListRoot.gameObject.SetActive(false);
                    if (boneCurveDropdownListRoot != null) boneCurveDropdownListRoot.gameObject.SetActive(false);
                    if (propertyDropdownListRoot != null) propertyDropdownListRoot.gameObject.SetActive(false);
                    break;
            }

            RefreshTimeline();

            if (undoable) RecordRevertibleAction(new UndoableSetEditMode(this, prevEditMode, editMode));
        }
        public void SetEditMode(int mode) => SetEditMode((EditMode)mode);

        #region Mirroring Mode
        [Serializable]
        public enum MirroringMode
        {
            Off, Relative, Absolute
        }
        public MirroringMode MirrorMode
        {
            get => CurrentSession == null ? MirroringMode.Off : CurrentSession.mirroringMode;
            set => SetMirroringMode(value);
        }
        public void SetMirroringMode(MirroringMode mode) 
        {
            if (CurrentSession == null) return;
            CurrentSession.SetMirroringMode(mode);
            if (mirroringWindow != null)
            {
                var dropdown = mirroringWindow.gameObject.GetComponentInChildren<UIDynamicDropdown>();
                if (dropdown != null) dropdown.SetSelectionText(mode.ToString().ToLower());  
            }
        }
        public void SetMirroringMode(int mode) => SetMirroringMode((MirroringMode)mode);
        public void SetMirroringMode(string mode)
        {
            if (Enum.TryParse<MirroringMode>(mode, out var result)) SetMirroringMode(result);
        }
        #endregion

#if BULKOUT_ENV
        [Header("Editor Setup")]
        public string additiveEditorSetupScene = "sc_RLD-Add"; // Paid Asset Integration https://assetstore.unity.com/packages/tools/modeling/runtime-level-design-52325
#else
        [Header("Editor Setup")]
        public string additiveEditorSetupScene = "";
#endif
        [Tooltip("Primary object used for manipulating the scene.")] 
        public RuntimeEditor runtimeEditor;

        public void RefreshRootObjects()
        {
            if (runtimeEditor == null) return;

            _tempGameObjects.Clear();
            var scene = SceneManager.GetActiveScene();
            scene.GetRootGameObjects(_tempGameObjects);
            runtimeEditor.SetExternalRootObjects(_tempGameObjects);
            _tempGameObjects.Clear();
        }

        [Tooltip("The UI element used to display the list of imported animatables and their animations.")]
        public UICategorizedList importedAnimatablesList;

        public SceneSwap sceneSwapper; 
        public void QuitToPreviousScene(int fallbackSceneId)
        {
            void Swap()
            {
                sceneSwapper.SwapToPreviousOrDefault(fallbackSceneId);
            }
            void SaveSwap()
            {
                SaveSessionInDefaultDirectory(CurrentSession);  
                Swap();
            }

            if (CurrentSession != null && CurrentSession.IsDirty)
            {
                ShowPopupYesNoCancel("UNSAVED CHANGES", $"You have unsaved changes. Do you want to save them before leaving?", SaveSwap, Swap, null); 
            }
            else Swap();
        }

        [Header("Windows")]
        public AnimationTimeline timelineWindow;
        public RectTransform animatableImporterWindow;
        public RectTransform newAnimationWindow;
        public RectTransform browseAnimationsWindow;
        public RectTransform compilationWindow;
        public RectTransform curveEditorWindow;
        protected AnimationCurveEditor curveEditor;
        public AnimationCurveEditor CurveEditor
        {
            get
            {
                if (curveEditor == null && curveEditorWindow != null) curveEditor = curveEditorWindow.GetComponentInChildren<AnimationCurveEditor>(true);
                return curveEditor;
            }
        }
        public void RedrawAllCurves()
        {
            if (curveRenderer != null && curveRenderer.gameObject.activeSelf) RefreshCurveRenderer(true);
            if (curveEditorWindow != null && curveEditorWindow.gameObject.activeSelf && curveEditor != null) curveEditor.Redraw();         
        }
        public RectTransform physiqueEditorWindow;
        protected PhysiqueEditorWindow physiqueEditor;
        public PhysiqueEditorWindow PhysiqueEditor
        {
            get
            {
                if (physiqueEditor == null && physiqueEditorWindow != null) physiqueEditor = physiqueEditorWindow.GetComponentInChildren<PhysiqueEditorWindow>(true);
                return physiqueEditor;
            }
        }
        public void OpenPhysiqueEditor()
        {
            if (physiqueEditorWindow == null) return;
            var activeObj = ActiveAnimatable;
            if (activeObj == null) return;

            physiqueEditorWindow.gameObject.SetActive(true);
            physiqueEditorWindow.SetAsLastSibling();

            if (activeObj.muscleController == null)
            {
                physiqueEditorWindow.gameObject.SetActive(false);
            }
            else
            {
                var editor = PhysiqueEditor;
                if (editor != null) editor.Character = activeObj.muscleController; 
            }

        }

        public RectTransform animationSettingsWindow;
        protected const string str_sampleRate = "SampleRate";
        protected const string str_baseData = "BaseData";
        protected const string str_default = "Default";
        protected const string str_target = "Target";
        protected const string str_targetSnapshot = "TargetSnapshot";
        protected const string str_time = "Time";
        protected const string str_currentText1 = "Current-Text";
        public void OpenAnimationSettingsWindow() => OpenAnimationSettingsWindow(animationSettingsWindow);
        public void OpenAnimationSettingsWindow(AnimationSource source) => OpenAnimationSettingsWindow(animationSettingsWindow, source);
        public void OpenAnimationSettingsWindow(RectTransform animationSettingsWindow) => OpenAnimationSettingsWindow(animationSettingsWindow, CurrentSource); 
        public void OpenAnimationSettingsWindow(RectTransform animationSettingsWindow, AnimationSource source)
        {
            if (animationSettingsWindow == null) return;

            animationSettingsWindow.gameObject.SetActive(source != null);
            if (source == null) return;
            animationSettingsWindow.SetAsLastSibling();

            RefreshAnimationSettingsWindow(animationSettingsWindow, source);
        }

        public struct UndoableSetAnimationSourceName : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public AnimationSource source;
            public string prevName, newName;

            public UndoableSetAnimationSourceName(AnimationEditor editor, AnimationSource source, string prevName, string newName)
            {
                this.editor = editor;
                this.source = source;
                this.prevName = prevName;
                this.newName = newName;
                undoState = false;
            }

            public void Reapply()
            {
                if (source == null) return;
                source.DisplayName = newName;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Revert()
            {
                if (source == null) return;
                source.DisplayName = prevName;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }
            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableSetAnimationSourceSampleRate : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public AnimationSource source;
            public int prevSampleRate, sampleRate;

            public UndoableSetAnimationSourceSampleRate(AnimationEditor editor, AnimationSource source, int prevSampleRate, int sampleRate)
            {
                this.editor = editor;
                this.source = source;
                this.prevSampleRate = prevSampleRate;
                this.sampleRate = sampleRate;
                undoState = false;
            }

            public void Reapply()
            {
                if (source == null) return;
                source.SampleRate = sampleRate;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Revert()
            {
                if (source == null) return;
                source.SampleRate = prevSampleRate;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }
            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableSetBaseData : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public AnimationSource source;
            public AnimationSource.BaseDataType prevDataType, newDataType;
            public AnimationSource prevBaseDataTarget, newBaseDataTarget;
            public float prevBaseDataReferenceTime, newBaseDataReferenceTime;

            public UndoableSetBaseData(AnimationEditor editor, AnimationSource source, AnimationSource.BaseDataType prevDataType, AnimationSource.BaseDataType newDataType, AnimationSource prevBaseDataTarget, AnimationSource newBaseDataTarget, float prevBaseDataReferenceTime, float newBaseDataReferenceTime)
            {
                this.editor = editor;
                this.source = source;
                this.prevDataType = prevDataType;
                this.newDataType = newDataType;
                this.prevBaseDataTarget = prevBaseDataTarget;
                this.newBaseDataTarget = newBaseDataTarget;
                this.prevBaseDataReferenceTime = prevBaseDataReferenceTime;
                this.newBaseDataReferenceTime = newBaseDataReferenceTime;

                undoState = false;
            }

            public void Reapply()
            {
                if (source == null) return;

                source.BaseDataMode = newDataType;
                source.BaseDataReferenceTime = newBaseDataReferenceTime;
                source.BaseDataSource = newBaseDataTarget;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Revert()
            {
                if (source == null) return;

                source.BaseDataMode = prevDataType;
                source.BaseDataReferenceTime = prevBaseDataReferenceTime;
                source.BaseDataSource = prevBaseDataTarget;
                if (editor != null) editor.OpenAnimationSettingsWindow(source);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }
            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public void RefreshAnimationSettingsWindow(AnimationSource source) => RefreshAnimationSettingsWindow(animationSettingsWindow, source); 
        public void RefreshAnimationSettingsWindow(RectTransform animationSettingsWindow, AnimationSource source)
        {
            if (animationSettingsWindow == null || source == null || !animationSettingsWindow.gameObject.activeSelf) return;

            var animatable = ActiveAnimatable;
            if (animatable == null) return;

            CustomEditorUtils.SetInputFieldTextByName(animationSettingsWindow, _nameTag, source.DisplayName);
            CustomEditorUtils.SetInputFieldTextByName(animationSettingsWindow, str_sampleRate, (source.rawAnimation == null ? CustomAnimation.DefaultJobCurveSampleRate : source.rawAnimation.jobCurveSampleRate).ToString());

            CustomEditorUtils.SetInputFieldOnEndEditActionByName(animationSettingsWindow, _nameTag, (string name) =>
            {
                string prevName = source.DisplayName;
                source.DisplayName = name;
                RecordRevertibleAction(new UndoableSetAnimationSourceName(this, source, prevName, source.DisplayName));
            });
            CustomEditorUtils.SetInputFieldOnEndEditActionByName(animationSettingsWindow, str_sampleRate, (string value) =>
            {
                if (source.rawAnimation != null && int.TryParse(value, out var valInt))
                {
                    int prevSampleRate = source.SampleRate;
                    source.SampleRate = valInt;
                    RecordRevertibleAction(new UndoableSetAnimationSourceSampleRate(this, source, prevSampleRate, source.SampleRate));
                }
            });

            var baseData = animationSettingsWindow.FindDeepChildLiberal(str_baseData);
            if (baseData != null)
            {
                var modeDropdown = baseData.FindDeepChildLiberal(str_mode);
                if (modeDropdown != null)
                {

                    var target = baseData.FindDeepChildLiberal(str_target);
                    var time = baseData.FindDeepChildLiberal(str_time); 

                    void SetSourceBaseDataMode(AnimationSource.BaseDataType mode, bool undoable)
                    {
                        var undo = new UndoableSetBaseData(this, source, source.BaseDataMode, mode, source.BaseDataSource, null, source.BaseDataReferenceTime, 0);

                        source.BaseDataMode = mode;
                        CustomEditorUtils.SetComponentTextByName(modeDropdown, str_currentText1, source.BaseDataMode == AnimationSource.BaseDataType.AnimationSource ? "target" : source.BaseDataMode == AnimationSource.BaseDataType.AnimationSourceSnapshot ? "target_snapshot" : "default");
                        
                        if (target != null)
                        { 
                            CustomEditorUtils.SetInputFieldText(target, source.BaseDataSource == null ? string.Empty : source.BaseDataSource.DisplayName, true, true);   
                            CustomEditorUtils.SetInputFieldOnEndEditAction(target, (string val) =>
                            {
                                var undo = new UndoableSetBaseData(this, source, source.BaseDataMode, mode, source.BaseDataSource, null, source.BaseDataReferenceTime, 0);

                                if (string.IsNullOrEmpty(val))
                                {
                                    source.BaseDataSource = null;
                                } 
                                else if (animatable.animationBank != null)
                                {
                                    val = val.Trim();
                                    bool flag = true;
                                    foreach (var source_ in animatable.animationBank)
                                    {
                                        if (source_ == null || source_.DisplayName.Trim() != val) continue;

                                        source.BaseDataSource = source_; 
                                        flag = false;
                                        break;
                                    }

                                    if (flag) source.BaseDataSource = null;
                                }

                                undo.newDataType = source.BaseDataMode;
                                undo.newBaseDataTarget = source.BaseDataSource;
                                undo.newBaseDataReferenceTime = source.BaseDataReferenceTime;
                                RecordRevertibleAction(undo);
                            });
                            target.gameObject.SetActive(mode == AnimationSource.BaseDataType.AnimationSource || mode == AnimationSource.BaseDataType.AnimationSourceSnapshot);
                        }

                        if (time != null)
                        { 
                            CustomEditorUtils.SetInputFieldText(time, source.BaseDataReferenceTime.ToString(), true, true); 
                            CustomEditorUtils.SetInputFieldOnEndEditAction(time, (string val) => 
                            {
                                if (float.TryParse(val, out float timeVal)) 
                                {
                                    var undo = new UndoableSetBaseData(this, source, source.BaseDataMode, mode, source.BaseDataSource, null, source.BaseDataReferenceTime, 0);

                                    source.BaseDataReferenceTime = timeVal;

                                    undo.newDataType = source.BaseDataMode;
                                    undo.newBaseDataTarget = source.BaseDataSource;
                                    undo.newBaseDataReferenceTime = source.BaseDataReferenceTime;
                                    RecordRevertibleAction(undo);
                                }
                            });
                            time.gameObject.SetActive(mode == AnimationSource.BaseDataType.AnimationSourceSnapshot);
                        }

                        if (undoable)
                        {
                            undo.newDataType = source.BaseDataMode;
                            undo.newBaseDataTarget = source.BaseDataSource;
                            undo.newBaseDataReferenceTime = source.BaseDataReferenceTime;
                            RecordRevertibleAction(undo);
                        }
                    }

                    SetSourceBaseDataMode(source.BaseDataMode, false); 

                    CustomEditorUtils.SetButtonOnClickActionByName(modeDropdown, str_default, () => SetSourceBaseDataMode(AnimationSource.BaseDataType.Default, true), true, true, false); 
                    CustomEditorUtils.SetButtonOnClickActionByName(modeDropdown, str_target, () => SetSourceBaseDataMode(AnimationSource.BaseDataType.AnimationSource, true), true, true, false);
                    CustomEditorUtils.SetButtonOnClickActionByName(modeDropdown, str_targetSnapshot, () => SetSourceBaseDataMode(AnimationSource.BaseDataType.AnimationSourceSnapshot, true), true, true, false); 
                }
            }

        }

        public RectTransform animationRetimingWindow;
        public const string str_title = "title";
        public const string str_header = "header";
        public const string str_remove = "remove";

        public delegate void ScrubAnimationTimelineDelegate(CustomAnimation anim, float time);
        public void OpenAnimationRetimingWindow(VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => OpenAnimationRetimingWindow(animationRetimingWindow, onApply, onCancel, onScrub);
        public void OpenAnimationRetimingWindow(AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => OpenAnimationRetimingWindow(animationRetimingWindow, browseAnimationsWindow, CurrentSession, source, onApply, onCancel, onScrub, GetPlaybackPosition, OpenContextMenuMain, contextMenuMain);
        public void OpenAnimationRetimingWindow(RectTransform animationRetimingWindow, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => OpenAnimationRetimingWindow(animationRetimingWindow, browseAnimationsWindow, CurrentSession, CurrentSource, onApply, onCancel, onScrub, GetPlaybackPosition, OpenContextMenuMain, contextMenuMain);
        public static void OpenAnimationRetimingWindow(RectTransform animationRetimingWindow, RectTransform animationSelectionWindow, Session session, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub, FloatParameterlessDelegate getPlaybackPosition, VoidParameterlessDelegate openContextMenu, RectTransform contextMenuObj)
        {
            if (animationRetimingWindow == null) return;
            
            animationRetimingWindow.gameObject.SetActive(source != null); 
            if (source == null) return;
            animationRetimingWindow.SetAsLastSibling();
            
            RefreshAnimationRetimingWindow(animationRetimingWindow, session, source, animationSelectionWindow, onApply,  onCancel, onScrub, getPlaybackPosition, openContextMenu, contextMenuObj);
        }

        public void OpenBrowseSessionAnimationsWindow(ImportAnimationDelegate callback, string title, bool ignoreCurrentSource) => OpenBrowseSessionAnimationsWindow(browseAnimationsWindow, CurrentSession, callback, title, ignoreCurrentSource);
        public void OpenBrowseSessionAnimationsWindow(Session session, ImportAnimationDelegate callback, string title, bool ignoreCurrentSource) => OpenBrowseSessionAnimationsWindow(browseAnimationsWindow, session, callback, title, ignoreCurrentSource);
        public static void OpenBrowseSessionAnimationsWindow(RectTransform browseAnimationsWindow, Session session, ImportAnimationDelegate callback, string title, bool ignoreCurrentSource)
        {
            OpenBrowseAnimationsWindow(browseAnimationsWindow, callback, title, (UICategorizedList animationsList, AddSelectableAnimationDelegate addListMember) =>
            {
                if (session.importedObjects == null) return;

                for (int a = 0; a < session.importedObjects.Count; a++)
                {
                    var obj = session.importedObjects[a];
                    if (obj == null || obj.animationBank == null || obj.animationBank.Count <= 0) continue;

                    var cat = animationsList.AddOrGetCategory(obj.displayName);
                    foreach (var source in obj.animationBank)
                    {
                        if (source == null || source.rawAnimation == null || (ignoreCurrentSource && ReferenceEquals(source, obj.CurrentSource))) continue;

                        addListMember(source.DisplayName, source.rawAnimation, cat); 
                    }
                    if (cat.Members == null || cat.Members.Count <= 0) animationsList.DeleteCategory(cat); 
                }
            });
        }

        [Serializable]
        public class AnimationRetimingModule
        {
            [NonSerialized]
            public CustomAnimation targetAnimation;

            public float targetAnimationLength;
            public float referenceAnimationLength;

            public float startTimeRemap = 0f;
            /// <summary>
            /// The scale of the reference animation length to map the target animation length to.
            /// </summary>
            public float lengthScale = 1f;

            public bool rebuildRootPosition = true;
            public bool rebuildRootRotation;
            public string rootBoneName;

            [Serializable]
            public class Marker
            {
                public float targetPos;
                public float referencePos;

                public Color color;

                [NonSerialized]
                public RectTransform markerTarget;
                [NonSerialized]
                public RectTransform markerReference; 
            }

            public List<Marker> markers = new List<Marker>();

            private static readonly List<AnimationCurveEditor.KeyframeStateRaw> tempKeys = new List<AnimationCurveEditor.KeyframeStateRaw>();
            private static readonly List<ITransformCurve.Frame> tempTransformFrames= new List<ITransformCurve.Frame>();
            private static readonly List<IPropertyCurve.Frame> tempPropertyFrames = new List<IPropertyCurve.Frame>();
            private static readonly List<CustomAnimation.Event> tempEvents = new List<CustomAnimation.Event>();

            public void Apply()
            {
                if (targetAnimation == null || targetAnimationLength <= 0) return;

                float originalLength = targetAnimationLength;
                float newLength = referenceAnimationLength * lengthScale;
                float lengthRatio = newLength / originalLength;

                if (float.IsNaN(lengthRatio) || float.IsInfinity(lengthRatio))
                {
                    swole.LogWarning("Length ratio is invalid. Skipping.");
                    return;
                } 

                float newStartTime = startTimeRemap * originalLength * lengthRatio;  

                #region Resize Time
                float RemapLocalTime(float time, float newStartTime, float newLength, float lengthScale)
                {
                    time = (time * lengthScale) - newStartTime;
                    while (time < 0 && newLength > 0) time += newLength; 
                    while (time > newLength && newLength > 0) time -= newLength; 

                    return time;
                }
                void ResizeAnimationCurve(EditableAnimationCurve curve, float newStartTime, float animLength, float lengthScale)
                {
                    if (curve == null || curve.length <= 0) return;

                    tempKeys.Clear();
                    tempKeys.AddRange(curve.Keys);

                    for (int a = 0; a < tempKeys.Count; a++)
                    {
                        var key = tempKeys[a];
                        key.time = key.tempFloat = RemapLocalTime(key.time, newStartTime, animLength, lengthScale);
                        tempKeys[a] = key;
                    }

                    var state = curve.State;
                    state.keyframes = tempKeys.ToArray();
                    curve.SetState(state, false, false);

                    tempKeys.Clear();
                }
                CustomAnimation.Event[] ResizeAnimationEvents(ICollection<CustomAnimation.Event> events, float newStartTime, float animLength, float lengthScale)
                {
                    if (events == null || events.Count <= 0) return null;

                    tempEvents.Clear();
                    tempEvents.AddRange(events);

                    for (int a = 0; a < tempEvents.Count; a++)
                    {
                        var key = tempEvents[a];
                        key.TimelinePosition = key.tempFloat = RemapLocalTime(key.TimelinePosition, newStartTime, animLength, lengthScale);
                        tempEvents[a] = key;
                    }

                    var output = tempEvents.ToArray();

                    tempEvents.Clear();
                    return output;
                }
                void ResizeTransformLinearCurve(TransformLinearCurve curve, float newStartTime, float animLength, float lengthScale)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempTransformFrames.Clear();
                    tempTransformFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempTransformFrames.Count; a++)
                    {
                        var key = tempTransformFrames[a];

                        float keyTime = key.timelinePosition / (float)targetAnimation.framesPerSecond;
                        key.tempFloat = RemapLocalTime(keyTime, newStartTime, animLength, lengthScale);
                        key.timelinePosition = Mathf.RoundToInt(key.tempFloat * targetAnimation.framesPerSecond);

                        tempTransformFrames[a] = key;
                    }

                    curve.frames = tempTransformFrames.ToArray();

                    tempTransformFrames.Clear();
                }
                void ResizePropertyLinearCurve(PropertyLinearCurve curve, float newStartTime, float animLength, float lengthScale)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempPropertyFrames.Clear();
                    tempPropertyFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempPropertyFrames.Count; a++)
                    {
                        var key = tempPropertyFrames[a];

                        float keyTime = key.timelinePosition / (float)targetAnimation.framesPerSecond;
                        key.tempFloat = RemapLocalTime(keyTime, newStartTime, animLength, lengthScale);
                        key.timelinePosition = Mathf.RoundToInt(key.tempFloat * targetAnimation.framesPerSecond);

                        tempPropertyFrames[a] = key;
                    }

                    curve.frames = tempPropertyFrames.ToArray();

                    tempPropertyFrames.Clear();
                }
                #endregion

                float timeOfOriginalStart = RemapLocalTime(0f, newStartTime, newLength, lengthRatio);

                #region Remap Time
                bool GetRemappedTime(float time, float startTarget, float endTarget, float startReference, float endReference, out float result) 
                {
                    result = time;
                    if (time < startTarget || time > endTarget) return false;

                    result = math.remap(startTarget, endTarget, startReference, endReference, time);
                    return true;
                }
                void RetimeAnimationCurve(EditableAnimationCurve curve, float startTarget, float endTarget, float startReference, float endReference)
                {
                    if (curve == null || curve.length <= 0) return;

                    tempKeys.Clear();
                    tempKeys.AddRange(curve.Keys);

                    for (int a = 0; a < tempKeys.Count; a++)
                    {
                        var key = tempKeys[a];
                        if (GetRemappedTime(key.time, startTarget, endTarget, startReference, endReference, out float newTime))
                        {
                            key.tempFloat = newTime;
                        }
                        tempKeys[a] = key;
                    }

                    var state = curve.State;
                    state.keyframes = tempKeys.ToArray();
                    curve.SetState(state, false, false);

                    tempKeys.Clear();
                }
                CustomAnimation.Event[] RetimeAnimationEvents(ICollection<CustomAnimation.Event> events, float startTarget, float endTarget, float startReference, float endReference)
                {
                    if (events == null || events.Count <= 0) return null;

                    tempEvents.Clear();
                    tempEvents.AddRange(events);

                    for (int a = 0; a < tempEvents.Count; a++)
                    {
                        var key = tempEvents[a];
                        if (GetRemappedTime(key.TimelinePosition, startTarget, endTarget, startReference, endReference, out float newTime))
                        {
                            key.tempFloat = newTime;
                        }
                        tempEvents[a] = key;
                    }

                    var output = tempEvents.ToArray();

                    tempEvents.Clear();
                    return output;
                }
                void RetimeTransformLinearCurve(TransformLinearCurve curve, float startTarget, float endTarget, float startReference, float endReference)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempTransformFrames.Clear();
                    tempTransformFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempTransformFrames.Count; a++)
                    {
                        var key = tempTransformFrames[a];

                        float keyTime = key.timelinePosition / (float)targetAnimation.framesPerSecond;         
                        if (GetRemappedTime(keyTime, startTarget, endTarget, startReference, endReference, out float newTime))
                        {
                            key.tempFloat = newTime;
                        }

                        tempTransformFrames[a] = key;
                    }

                    curve.frames = tempTransformFrames.ToArray();

                    tempTransformFrames.Clear();
                }
                void RetimePropertyLinearCurve(PropertyLinearCurve curve, float startTarget, float endTarget, float startReference, float endReference)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempPropertyFrames.Clear();
                    tempPropertyFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempPropertyFrames.Count; a++)
                    {
                        var key = tempPropertyFrames[a];

                        float keyTime = key.timelinePosition / (float)targetAnimation.framesPerSecond;
                        if (GetRemappedTime(keyTime, startTarget, endTarget, startReference, endReference, out float newTime))
                        {
                            key.tempFloat = newTime;
                        }

                        tempPropertyFrames[a] = key;
                    }

                    curve.frames = tempPropertyFrames.ToArray(); 

                    tempPropertyFrames.Clear();
                }
                
                #endregion

                #region Apply Changes

                void ApplyChangesAnimationCurve(EditableAnimationCurve curve)
                {
                    if (curve == null || curve.length <= 0) return;

                    tempKeys.Clear();
                    tempKeys.AddRange(curve.Keys);

                    for (int a = 0; a < tempKeys.Count; a++)
                    {
                        var key = tempKeys[a];
                        key.time = key.tempFloat;
                        tempKeys[a] = key;
                    }

                    tempKeys.Sort(AnimationUtils.CompareKey);
                    curve.Keys = tempKeys.ToArray();
                    
                    tempKeys.Clear();
                }
                CustomAnimation.Event[] ApplyChangesAnimationEvents(ICollection<CustomAnimation.Event> events)
                {
                    if (events == null || events.Count <= 0) return null;

                    tempEvents.Clear();
                    tempEvents.AddRange(events);

                    for (int a = 0; a < tempEvents.Count; a++)
                    {
                        var key = tempEvents[a];
                        key.TimelinePosition = key.tempFloat;
                        tempEvents[a] = key;
                    }

                    tempEvents.Sort(AnimationUtils.CompareEvent);
                    var output = tempEvents.ToArray();

                    tempEvents.Clear();
                    return output;
                }
                void ApplyChangesTransformLinearCurve(TransformLinearCurve curve)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempTransformFrames.Clear();
                    tempTransformFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempTransformFrames.Count; a++)
                    {
                        var key = tempTransformFrames[a];
                        key.timelinePosition = Mathf.RoundToInt(key.tempFloat * targetAnimation.framesPerSecond);
                        tempTransformFrames[a] = key;
                    }

                    tempTransformFrames.Sort(AnimationUtils.CompareKey);
                    curve.frames = tempTransformFrames.ToArray();

                    tempTransformFrames.Clear();
                }
                void ApplyChangesPropertyLinearCurve(PropertyLinearCurve curve)
                {
                    if (curve == null || curve.frames == null || curve.FrameLength <= 0) return;

                    tempPropertyFrames.Clear();
                    tempPropertyFrames.AddRange(curve.frames);

                    for (int a = 0; a < tempPropertyFrames.Count; a++)
                    {
                        var key = tempPropertyFrames[a];
                        key.timelinePosition = Mathf.RoundToInt(key.tempFloat * targetAnimation.framesPerSecond);
                        tempPropertyFrames[a] = key;
                    }

                    tempTransformFrames.Sort(AnimationUtils.CompareKey);
                    curve.frames = tempPropertyFrames.ToArray();

                    tempPropertyFrames.Clear();
                }
                #endregion

                if (targetAnimation.transformCurves != null)
                {
                    for (int b = 0; b < targetAnimation.transformCurves.Length; b++)
                    {
                        var curve = targetAnimation.transformCurves[b];
                        if (curve == null) continue;

                        ResizeAnimationCurve(curve.localPositionCurveX, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localPositionCurveY, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localPositionCurveZ, newStartTime, newLength, lengthRatio); 

                        ResizeAnimationCurve(curve.localRotationCurveX, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localRotationCurveY, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localRotationCurveZ, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localRotationCurveW, newStartTime, newLength, lengthRatio);

                        ResizeAnimationCurve(curve.localScaleCurveX, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localScaleCurveY, newStartTime, newLength, lengthRatio);
                        ResizeAnimationCurve(curve.localScaleCurveZ, newStartTime, newLength, lengthRatio);
                    }
                }
                if (targetAnimation.transformLinearCurves != null)
                {
                    for (int b = 0; b < targetAnimation.transformLinearCurves.Length; b++)
                    {
                        var curve = targetAnimation.transformLinearCurves[b];
                        if (curve == null || curve.frames == null) continue;

                        ResizeTransformLinearCurve(curve, newStartTime, newLength, lengthRatio);
                    }
                }
                if (targetAnimation.propertyCurves != null)
                {
                    for (int b = 0; b < targetAnimation.propertyCurves.Length; b++)
                    {
                        var curve = targetAnimation.propertyCurves[b];
                        if (curve == null) continue;

                        ResizeAnimationCurve(curve.propertyValueCurve, newStartTime, newLength, lengthRatio);
                    }
                }
                if (targetAnimation.propertyLinearCurves != null)
                {
                    for (int b = 0; b < targetAnimation.propertyLinearCurves.Length; b++)
                    {
                        var curve = targetAnimation.propertyLinearCurves[b];
                        if (curve == null || curve.frames == null) continue;

                        ResizePropertyLinearCurve(curve, newStartTime, newLength, lengthRatio);
                    }
                }
                if (targetAnimation.events != null)
                {
                    targetAnimation.events = ResizeAnimationEvents(targetAnimation.events, newStartTime, newLength, lengthRatio);
                }

                List<Marker> tempMarkers = new List<Marker>(markers);
                tempMarkers.RemoveAll(i => i.targetPos < 0.00001f || Mathf.Abs(targetAnimationLength - i.targetPos) < 0.00001f || i.targetPos > targetAnimationLength); 
                tempMarkers.RemoveAll(i => i.referencePos < 0.00001f || Mathf.Abs(newLength - i.referencePos) < 0.00001f || i.referencePos > newLength); 
                tempMarkers.Add(new Marker()
                {
                     targetPos = 0,
                     referencePos = 0
                });
                tempMarkers.Add(new Marker()
                {
                    targetPos = targetAnimationLength,
                    referencePos = newLength
                });
                tempMarkers.Sort((Marker a, Marker b) => Math.Sign(a.targetPos - b.targetPos)); 
                for (int a = 0; a < tempMarkers.Count - 1; a++) 
                {
                    var markerA = tempMarkers[a]; 
                    var markerB = tempMarkers[a + 1]; 

                    var targetPosA = markerA.targetPos * lengthRatio;
                    var targetPosB = markerB.targetPos * lengthRatio; 

                    if (targetAnimation.transformCurves != null)
                    {
                        for (int b = 0; b < targetAnimation.transformCurves.Length; b++)
                        {
                            var curve = targetAnimation.transformCurves[b];
                            if (curve == null) continue;

                            RetimeAnimationCurve(curve.localPositionCurveX, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localPositionCurveY, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localPositionCurveZ, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);

                            RetimeAnimationCurve(curve.localRotationCurveX, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localRotationCurveY, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localRotationCurveZ, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localRotationCurveW, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);

                            RetimeAnimationCurve(curve.localScaleCurveX, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localScaleCurveY, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                            RetimeAnimationCurve(curve.localScaleCurveZ, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                        }
                    }

                    if (targetAnimation.transformLinearCurves != null)
                    {
                        for (int b = 0; b < targetAnimation.transformLinearCurves.Length; b++)
                        {
                            var curve = targetAnimation.transformLinearCurves[b];
                            if (curve == null || curve.frames == null) continue;

                            RetimeTransformLinearCurve(curve, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                        }
                    }
                    if (targetAnimation.propertyCurves != null)
                    {
                        for (int b = 0; b < targetAnimation.propertyCurves.Length; b++)
                        {
                            var curve = targetAnimation.propertyCurves[b];
                            if (curve == null) continue;

                            RetimeAnimationCurve(curve.propertyValueCurve, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos);
                        }
                    } 
                    if (targetAnimation.propertyLinearCurves != null)
                    {
                        for (int b = 0; b < targetAnimation.propertyLinearCurves.Length; b++)
                        {
                            var curve = targetAnimation.propertyLinearCurves[b];
                            if (curve == null || curve.frames == null) continue; 

                            RetimePropertyLinearCurve(curve, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos); 
                        }
                    }
                    if (targetAnimation.events != null)
                    {
                        targetAnimation.events = RetimeAnimationEvents(targetAnimation.events, targetPosA, targetPosB, markerA.referencePos, markerB.referencePos); 
                    }
                }

                if (targetAnimation.transformCurves != null)
                {
                    for (int b = 0; b < targetAnimation.transformCurves.Length; b++)
                    {
                        var curve = targetAnimation.transformCurves[b];
                        if (curve == null) continue;

                        ApplyChangesAnimationCurve(curve.localPositionCurveX);
                        ApplyChangesAnimationCurve(curve.localPositionCurveY);
                        ApplyChangesAnimationCurve(curve.localPositionCurveZ);

                        ApplyChangesAnimationCurve(curve.localRotationCurveX);
                        ApplyChangesAnimationCurve(curve.localRotationCurveY);
                        ApplyChangesAnimationCurve(curve.localRotationCurveZ);
                        ApplyChangesAnimationCurve(curve.localRotationCurveW);

                        ApplyChangesAnimationCurve(curve.localScaleCurveX);
                        ApplyChangesAnimationCurve(curve.localScaleCurveY);
                        ApplyChangesAnimationCurve(curve.localScaleCurveZ);
                    }
                }
                if (targetAnimation.transformLinearCurves != null)
                {
                    for (int b = 0; b < targetAnimation.transformLinearCurves.Length; b++)
                    {
                        var curve = targetAnimation.transformLinearCurves[b];
                        if (curve == null || curve.frames == null) continue;

                        ApplyChangesTransformLinearCurve(curve);
                    }
                }
                if (targetAnimation.propertyCurves != null)
                {
                    for (int b = 0; b < targetAnimation.propertyCurves.Length; b++)
                    {
                        var curve = targetAnimation.propertyCurves[b];
                        if (curve == null) continue;

                        ApplyChangesAnimationCurve(curve.propertyValueCurve);
                    }
                }
                if (targetAnimation.propertyLinearCurves != null)
                {
                    for (int b = 0; b < targetAnimation.propertyLinearCurves.Length; b++)
                    {
                        var curve = targetAnimation.propertyLinearCurves[b];
                        if (curve == null || curve.frames == null) continue; 

                        ApplyChangesPropertyLinearCurve(curve);
                    }
                }
                if (targetAnimation.events != null)
                {
                    targetAnimation.events = ApplyChangesAnimationEvents(targetAnimation.events); 
                }

                if (startTimeRemap > 0 && !string.IsNullOrWhiteSpace(rootBoneName))
                {
                    if (rebuildRootPosition)
                    {
                        void RebuildRootPositionCurve(EditableAnimationCurve curve)
                        {
                            if (curve == null) return;

                            var keys = curve.Keys;
                            if (keys == null || keys.Length <= 1) return;

                            var startKey = keys[0];
                            if (startKey.time >= timeOfOriginalStart) return;

                            var originalStartKey = startKey;
                            for(int a = 1; a < keys.Length; a++)
                            {
                                var key = keys[a];
                                if (key.time < timeOfOriginalStart) continue;

                                originalStartKey = key;
                                break;
                            }

                            float offset = originalStartKey.value - startKey.value;
                            float delta = 0f;
                            for(int a = 1; a < keys.Length; a++)
                            {
                                var key = keys[a];
                                if (key.time >= timeOfOriginalStart) break;

                                var prevKey = keys[a - 1];

                                delta += key.value - prevKey.value;
                            }

                            for(int a = 0; a < keys.Length; a++)
                            {
                                var key = keys[a];

                                if (key.time < timeOfOriginalStart)
                                {
                                    key.value = key.value + offset;
                                } 
                                else
                                {
                                    key.value = key.value + delta;
                                }

                                keys[a] = key;
                            }

                            curve.Keys = keys;
                        }

                        for (int b = 0; b < targetAnimation.transformCurves.Length; b++)
                        {
                            var curve = targetAnimation.transformCurves[b];
                            if (curve == null || curve.TransformName != rootBoneName) continue;

                            RebuildRootPositionCurve(curve.localPositionCurveX);
                            RebuildRootPositionCurve(curve.localPositionCurveY);
                            RebuildRootPositionCurve(curve.localPositionCurveZ);
                        }
                    }

                    if (rebuildRootRotation)
                    {
                        Dictionary<float, Quaternion> keyValues = new Dictionary<float, Quaternion>();
                        for (int b = 0; b < targetAnimation.transformCurves.Length; b++)
                        {
                            var curve = targetAnimation.transformCurves[b];
                            if (curve == null || curve.TransformName != rootBoneName) continue;

                            Quaternion SampleCurves(float time)
                            {
                                var rot = Quaternion.identity;

                                if (curve.localRotationCurveX != null && curve.localRotationCurveX.length > 0) rot.x = curve.localRotationCurveX.Evaluate(time);
                                if (curve.localRotationCurveY != null && curve.localRotationCurveY.length > 0) rot.y = curve.localRotationCurveY.Evaluate(time);
                                if (curve.localRotationCurveZ != null && curve.localRotationCurveZ.length > 0) rot.z = curve.localRotationCurveZ.Evaluate(time);
                                if (curve.localRotationCurveW != null && curve.localRotationCurveW.length > 0) rot.w = curve.localRotationCurveW.Evaluate(time);

                                return rot;
                            }
                            void InsertIntoCurves(float time, Quaternion value)
                            {
                                if (curve.localRotationCurveX != null)
                                {
                                    curve.localRotationCurveX.AddOrReplaceKey(time, value.x, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                                }
                                if (curve.localRotationCurveY != null)
                                {
                                    curve.localRotationCurveY.AddOrReplaceKey(time, value.y, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); 
                                }
                                if (curve.localRotationCurveZ != null)
                                {
                                    curve.localRotationCurveZ.AddOrReplaceKey(time, value.z, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                                }
                                if (curve.localRotationCurveW != null)
                                {
                                    curve.localRotationCurveW.AddOrReplaceKey(time, value.w, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); 
                                }
                            }

                            keyValues.Clear();
                            if (curve.localRotationCurveX != null)
                            {
                                for (int c = 0; c < curve.localRotationCurveX.length; c++) 
                                { 
                                    var key = curve.localRotationCurveX[c];
                                    keyValues[key.time] = SampleCurves(key.time); 
                                }
                            }
                            if (curve.localRotationCurveY != null)
                            {
                                for (int c = 0; c < curve.localRotationCurveY.length; c++)
                                {
                                    var key = curve.localRotationCurveY[c];
                                    keyValues[key.time] = SampleCurves(key.time);
                                }
                            }
                            if (curve.localRotationCurveZ != null)
                            {
                                for (int c = 0; c < curve.localRotationCurveZ.length; c++)
                                {
                                    var key = curve.localRotationCurveZ[c];
                                    keyValues[key.time] = SampleCurves(key.time);
                                }
                            }
                            if (curve.localRotationCurveW != null)
                            {
                                for (int c = 0; c < curve.localRotationCurveW.length; c++)
                                {
                                    var key = curve.localRotationCurveW[c];
                                    keyValues[key.time] = SampleCurves(key.time); 
                                }
                            }

                            var startRot = Quaternion.identity;
                            var startRotTime = timeOfOriginalStart;
                            foreach(var entry in keyValues)
                            {
                                if (entry.Key < startRotTime)
                                {
                                    startRotTime = entry.Key;
                                    startRot = entry.Value;
                                }
                            }
                            if (startRotTime >= timeOfOriginalStart) continue;

                            var originalStartRot = SampleCurves(timeOfOriginalStart);

                            Quaternion offset = Quaternion.Inverse(startRot) * originalStartRot;

                            List<float> timesSorted = new List<float>(keyValues.Keys);
                            timesSorted.Sort(AnimationUtils.CompareTimelinePos);
                            Quaternion delta = Quaternion.identity;
                            for(int a = 1; a < timesSorted.Count; a++)
                            {
                                var keyTime = timesSorted[a];
                                if (keyTime >= timeOfOriginalStart) break;

                                var prevKeyTime = timesSorted[a - 1];

                                delta = (Quaternion.Inverse(keyValues[prevKeyTime]) * keyValues[keyTime]) * delta;
                            }

                            for (int a = 0; a < timesSorted.Count; a++)
                            {
                                Quaternion prevRot = Quaternion.identity;
                                if (a > 0) prevRot = keyValues[timesSorted[a - 1]]; 

                                var keyTime = timesSorted[a];

                                Quaternion rot;
                                if (keyTime < timeOfOriginalStart)
                                {
                                    rot = offset * keyValues[keyTime];
                                }
                                else
                                {
                                    rot = delta * keyValues[keyTime];
                                }

                                rot = Maths.EnsureQuaternionContinuity(prevRot, rot);
                                InsertIntoCurves(keyTime, rot);
                            }

                        }
                    }
                }
            }
        }

        private static readonly Vector3[] fourCornersArray = new Vector3[4];
        public void RefreshAnimationRetimingWindow(AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => RefreshAnimationRetimingWindow(animationRetimingWindow, CurrentSession, source, browseAnimationsWindow, onApply, onCancel, onScrub, GetPlaybackPosition, OpenContextMenuMain, contextMenuMain);
        public void RefreshAnimationRetimingWindow(Session session, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => RefreshAnimationRetimingWindow(animationRetimingWindow, session, source, browseAnimationsWindow, onApply, onCancel, onScrub, GetPlaybackPosition, OpenContextMenuMain, contextMenuMain);
        public void RefreshAnimationRetimingWindow(RectTransform animationRetimingWindow, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub) => RefreshAnimationRetimingWindow(animationRetimingWindow, CurrentSession, source, browseAnimationsWindow, onApply, onCancel, onScrub, GetPlaybackPosition, OpenContextMenuMain, contextMenuMain);
        public static void RefreshAnimationRetimingWindow(RectTransform animationRetimingWindow, Session session, AnimationSource source, RectTransform animationSelectionWindow, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel, ScrubAnimationTimelineDelegate onScrub, FloatParameterlessDelegate getPlaybackPosition, VoidParameterlessDelegate openContextMenu, RectTransform contextMenuObj) 
        {
            if (animationRetimingWindow == null || source == null || source.rawAnimation == null || !animationRetimingWindow.gameObject.activeSelf) return;

            var animatable = session.ActiveObject;
            if (animatable == null) return;

            CustomEditorUtils.SetComponentTextByName(animationRetimingWindow, str_title, $"RETIMING {source.DisplayName}");

            AnimationSource targetSource = source;
            CustomAnimation referenceAnim = null;

            Transform timelinesObj = animationRetimingWindow.FindDeepChildLiberal("timelines");
            Transform timelineLocalObj = null;
            Transform timelineReferenceObj = null;

            float localTimelinePos = 0f;

            Transform timelineLocalInnerObj = null;
            Transform timelineReferenceInnerObj = null;
            RectTransform timelineLocalInnerRT = null;
            RectTransform timelineReferenceInnerRT = null;

            PrefabPool localMarkersPool = null;
            PrefabPool referenceMarkersPool = null;
            
            Transform optionsObj = animationRetimingWindow.FindDeepChildLiberal("options");

            AnimationRetimingModule retimeObj = new AnimationRetimingModule();
            retimeObj.targetAnimation = source.rawAnimation;
            retimeObj.referenceAnimationLength = retimeObj.targetAnimationLength = targetSource.timelineLength; 

            if (timelinesObj != null)
            {
                timelineLocalObj = timelinesObj.FindDeepChildLiberal("timelineLocal");
                timelineReferenceObj = timelinesObj.FindDeepChildLiberal("timelineReference");

                if (timelineLocalObj != null)
                {
                    localMarkersPool = timelineLocalObj.GetComponent<PrefabPool>();
                    if (localMarkersPool == null)
                    {
                        var markerPrototype = timelineLocalObj.FindDeepChildLiberal("markerPrototype");
                        if (markerPrototype != null)
                        {
                            localMarkersPool = timelineLocalObj.gameObject.AddComponent<PrefabPool>(); 
                            localMarkersPool.ContainerTransform = markerPrototype.parent;
                            localMarkersPool.Reinitialize(markerPrototype.gameObject, PoolGrowthMethod.Incremental, 1, 1, 1000);
                            markerPrototype.gameObject.SetActive(false);
                        }
                    }
                }
                if (timelineReferenceObj != null)
                {
                    referenceMarkersPool = timelineReferenceObj.GetComponent<PrefabPool>(); 
                    if (referenceMarkersPool == null)
                    {
                        var markerPrototype = timelineReferenceObj.FindDeepChildLiberal("markerPrototype");
                        if (markerPrototype != null)
                        {
                            referenceMarkersPool = timelineReferenceObj.gameObject.AddComponent<PrefabPool>();
                            referenceMarkersPool.ContainerTransform = markerPrototype.parent;
                            referenceMarkersPool.Reinitialize(markerPrototype.gameObject, PoolGrowthMethod.Incremental, 1, 1, 1000);  
                            markerPrototype.gameObject.SetActive(false); 
                        }
                    }
                }
            }

            void RefreshMarkers()
            {
                if (retimeObj == null || retimeObj.markers == null) return;

                List<AnimationRetimingModule.Marker> toRemove = new List<AnimationRetimingModule.Marker>();
                foreach(var marker in retimeObj.markers)
                {
                    if (marker.targetPos < 0.00001f || Mathf.Abs(retimeObj.targetAnimationLength - marker.targetPos) < 0.00001f || marker.targetPos > retimeObj.targetAnimationLength)
                    {
                        toRemove.Add(marker);

                        if (localMarkersPool != null && marker.markerTarget != null)
                        {
                            localMarkersPool.Release(marker.markerTarget.gameObject);
                            marker.markerTarget.gameObject.SetActive(false);
                        }
                        if (referenceMarkersPool != null && marker.markerReference != null)
                        {
                            referenceMarkersPool.Release(marker.markerReference.gameObject);
                            marker.markerReference.gameObject.SetActive(false); 
                        }
                        continue;
                    }

                    if (marker.markerTarget != null)
                    {
                        var ancMin = marker.markerTarget.anchorMin;
                        var ancMax = marker.markerTarget.anchorMax;
                        ancMax.x = ancMin.x = marker.targetPos / retimeObj.targetAnimationLength;
                        marker.markerTarget.anchorMin = ancMin;
                        marker.markerTarget.anchorMax = ancMax;

                        var ap = marker.markerTarget.anchoredPosition;
                        ap.x = 0;
                        marker.markerTarget.anchoredPosition = ap; 
                    }

                    if (marker.markerReference != null)
                    {
                        var ancMin = marker.markerReference.anchorMin;
                        var ancMax = marker.markerReference.anchorMax;
                        ancMax.x = ancMin.x = marker.referencePos / retimeObj.referenceAnimationLength; 
                        marker.markerReference.anchorMin = ancMin;
                        marker.markerReference.anchorMax = ancMax;

                        var ap = marker.markerReference.anchoredPosition;
                        ap.x = 0; 
                        marker.markerReference.anchoredPosition = ap;
                    }
                }

                retimeObj.markers.RemoveAll(i => toRemove.Contains(i));
            }

            void CreateMarker(float normalizedTime, bool isReference)
            {
                if (localMarkersPool == null || referenceMarkersPool == null || timelineLocalInnerRT == null || timelineReferenceInnerRT == null || normalizedTime < 0.02f || normalizedTime > 0.98f) return;
                 
                if (localMarkersPool.TryGetNewInstance(out GameObject markerObjTarget) && referenceMarkersPool.TryGetNewInstance(out GameObject markerObjReference)) 
                { 
                    markerObjTarget.transform.SetParent(timelineLocalInnerRT, true);
                    markerObjReference.transform.SetParent(timelineReferenceInnerRT, true);

                    AnimationRetimingModule.Marker marker = new AnimationRetimingModule.Marker();
                    marker.markerTarget = markerObjTarget.GetComponent<RectTransform>();
                    marker.markerReference = markerObjReference.GetComponent<RectTransform>(); 

                    marker.targetPos = retimeObj.targetAnimationLength * normalizedTime;
                    marker.referencePos = retimeObj.referenceAnimationLength * normalizedTime; 

                    var ancMin = marker.markerTarget.anchorMin;
                    var ancMax = marker.markerTarget.anchorMax;
                    ancMin.x = normalizedTime;
                    ancMax.x = normalizedTime;
                    marker.markerTarget.anchorMin = ancMin;
                    marker.markerTarget.anchorMax = ancMax;

                    ancMin = marker.markerReference.anchorMin;
                    ancMax = marker.markerReference.anchorMax;
                    ancMin.x = normalizedTime;
                    ancMax.x = normalizedTime;
                    marker.markerReference.anchorMin = ancMin;
                    marker.markerReference.anchorMax = ancMax; 

                    var ap = marker.markerTarget.anchoredPosition;
                    ap.x = 0;
                    marker.markerTarget.anchoredPosition = ap;

                    ap = marker.markerReference.anchoredPosition;
                    ap.x = 0;
                    marker.markerReference.anchoredPosition = ap;    

                    if (retimeObj.markers == null) retimeObj.markers = new List<AnimationRetimingModule.Marker>();

                    int i = 0;
                    bool flag = true;
                    Color col = Color.white;
                    while (flag && i < 100)
                    {
                        flag = false;
                        col = UnityEngine.Random.ColorHSV(0f, 1f, 0.3f, 1f, 0.8f, 1f);
                        foreach (var marker_ in retimeObj.markers)
                        {
                            if (Vector3.Distance(new Vector3(col.r, col.g, col.b), new Vector3(marker_.color.r, marker_.color.g, marker_.color.b)) < 0.15f)
                            {
                                flag = true;
                                break;
                            }
                        }

                        i++;
                    }

                    marker.color = col;
                    retimeObj.markers.Add(marker);

                    Image imageTarget = markerObjTarget.GetComponentInChildren<Image>(true);
                    Image imageReference = markerObjReference.GetComponentInChildren<Image>(true);

                    if (imageTarget != null) imageTarget.color = col;
                    if (imageReference != null) imageReference.color = col;

                    var draggableTarget = markerObjTarget.AddOrGetComponent<UIDraggable>();
                    var draggableReference = markerObjReference.AddOrGetComponent<UIDraggable>(); 

                    draggableTarget.freeze = true;
                    draggableReference.freeze = true; 

                    draggableTarget.dragMouseButtonMask = MouseButtonMask.LeftMouseButton;
                    draggableReference.dragMouseButtonMask = MouseButtonMask.LeftMouseButton;

                    draggableTarget.clickMouseButtonMask = MouseButtonMask.RightMouseButton;
                    draggableReference.clickMouseButtonMask = MouseButtonMask.RightMouseButton; 

                    var draggableCanvasTarget = timelineLocalInnerRT.GetComponentInParent<Canvas>(true);
                    var draggableCanvasReference = timelineReferenceInnerRT.GetComponentInParent<Canvas>(true); 

                    void Delete()
                    {
                        if (marker == null) return;

                        if (marker.markerTarget != null && localMarkersPool != null)
                        {
                            localMarkersPool.Release(marker.markerTarget.gameObject);
                            marker.markerTarget.gameObject.SetActive(false);
                        }
                        if (marker.markerReference != null && referenceMarkersPool != null)
                        {
                            referenceMarkersPool.Release(marker.markerReference.gameObject);
                            marker.markerReference.gameObject.SetActive(false);
                        }

                        retimeObj.markers.Remove(marker); 
                    }
                    void DragTarget()
                    {
                        timelineLocalInnerRT.GetLocalCorners(fourCornersArray);
                        Vector2 min = new Vector2(Mathf.Min(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Min(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                        Vector2 max = new Vector2(Mathf.Max(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Max(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                        Vector2 range = max - min;
                        if (range.x != 0)
                        {
                            Vector3 cursorPos = timelineLocalInnerRT.InverseTransformPoint(draggableCanvasTarget.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(draggableCanvasTarget, CursorProxy.ScreenPosition)));
                            float posInContainer = Mathf.Clamp01((cursorPos.x - min.x) / range.x); 

                            var ancMin = marker.markerTarget.anchorMin;
                            var ancMax = marker.markerTarget.anchorMax;
                            ancMin.x = posInContainer;
                            ancMax.x = posInContainer;
                            marker.markerTarget.anchorMin = ancMin;
                            marker.markerTarget.anchorMax = ancMax;

                            var ap = marker.markerTarget.anchoredPosition;
                            ap.x = 0;
                            marker.markerTarget.anchoredPosition = ap; 

                            marker.targetPos = retimeObj.targetAnimationLength * posInContainer;
                        }
                    }
                    void DragReference()
                    {
                        timelineReferenceInnerRT.GetLocalCorners(fourCornersArray);
                        Vector2 min = new Vector2(Mathf.Min(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Min(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                        Vector2 max = new Vector2(Mathf.Max(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Max(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                        Vector2 range = max - min;
                        if (range.x != 0)
                        {
                            Vector3 cursorPos = timelineReferenceInnerRT.InverseTransformPoint(draggableCanvasReference.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(draggableCanvasReference, CursorProxy.ScreenPosition)));
                            float posInContainer = Mathf.Clamp01((cursorPos.x - min.x) / range.x);

                            var ancMin = marker.markerReference.anchorMin;
                            var ancMax = marker.markerReference.anchorMax;
                            ancMin.x = posInContainer;
                            ancMax.x = posInContainer;
                            marker.markerReference.anchorMin = ancMin;
                            marker.markerReference.anchorMax = ancMax;

                            var ap = marker.markerReference.anchoredPosition;
                            ap.x = 0;
                            marker.markerReference.anchoredPosition = ap;

                            marker.referencePos = retimeObj.referenceAnimationLength * posInContainer;
                        }
                    }
                    void RightClickMarker()
                    {
                        openContextMenu?.Invoke(); 

                        var deleteObj = contextMenuObj.FindDeepChildLiberal(_deleteMenuOptionName);
                        if (deleteObj != null)
                        {
                            SetButtonOnClickAction(deleteObj, Delete);
                            deleteObj.gameObject.SetActive(true);
                        }
                    }

                    if (draggableTarget.OnDragStart == null) draggableTarget.OnDragStart = new UnityEvent();
                    if (draggableReference.OnDragStart == null) draggableReference.OnDragStart = new UnityEvent();
                    if (draggableTarget.OnDragStep == null) draggableTarget.OnDragStep = new UnityEvent();
                    if (draggableReference.OnDragStep == null) draggableReference.OnDragStep = new UnityEvent();
                    draggableTarget.OnDragStart.RemoveAllListeners();
                    draggableReference.OnDragStart.RemoveAllListeners();
                    draggableTarget.OnDragStep.RemoveAllListeners();
                    draggableReference.OnDragStep.RemoveAllListeners();
                    draggableTarget.OnDragStart.AddListener(DragTarget);
                    draggableReference.OnDragStart.AddListener(DragReference);
                    draggableTarget.OnDragStep.AddListener(DragTarget);
                    draggableReference.OnDragStep.AddListener(DragReference);  

                    if (draggableTarget.OnClick == null) draggableTarget.OnClick = new UnityEvent();
                    if (draggableReference.OnClick == null) draggableReference.OnClick = new UnityEvent(); 
                    draggableTarget.OnClick.RemoveAllListeners();
                    draggableReference.OnClick.RemoveAllListeners();
                    draggableTarget.OnClick.AddListener(RightClickMarker);
                    draggableReference.OnClick.AddListener(RightClickMarker); 
                }
            }
            void SetupMarkerCreation(RectTransform timelineContainer, Canvas containerCanvas, UIDraggable timelineDraggable, RectTransform playbackPosRT, VoidParameterlessDelegate scrubTime, bool isReference)
            {
                timelineDraggable.dragMouseButtonMask = MouseButtonMask.LeftMouseButton;
                timelineDraggable.clickMouseButtonMask = MouseButtonMask.LeftMouseButton | MouseButtonMask.RightMouseButton;

                void ClickTimeline(PointerEventData eventData)
                {
                    if (eventData.button == PointerEventData.InputButton.Left)
                    {
                        scrubTime?.Invoke();
                        return;
                    }

                    if (contextMenuObj == null) return; 

                    openContextMenu?.Invoke();

                    var addMarker = contextMenuObj.FindDeepChildLiberal(_addMarkerMenuOptionName);
                    if (addMarker != null)
                    {
                        SetButtonOnClickAction(addMarker, () =>
                        {
                            float nTime = playbackPosRT == null ? 0.5f : playbackPosRT.anchorMin.x; 
                            CreateMarker(nTime, isReference); 
                        });
                        addMarker.gameObject.SetActive(true);
                    }

                    var addMarkerHere = contextMenuObj.FindDeepChildLiberal(_addMarkerHereOptionName); 
                    if (addMarkerHere != null)
                    {
                        var cursorScreenPos = CursorProxy.ScreenPosition;
                        SetButtonOnClickAction(addMarkerHere, () =>
                        {
                            float nTime = 0.5f; 
                            timelineContainer.GetLocalCorners(fourCornersArray);
                            Vector2 min = new Vector2(Mathf.Min(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Min(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                            Vector2 max = new Vector2(Mathf.Max(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Max(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                            Vector2 range = max - min;
                            if (range.x != 0)
                            {
                                Vector3 cursorPos = timelineContainer.InverseTransformPoint(containerCanvas.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(containerCanvas, cursorScreenPos)));
                                nTime = Mathf.Clamp01((cursorPos.x - min.x) / range.x);
                            }

                            CreateMarker(nTime, isReference);
                        });
                        addMarkerHere.gameObject.SetActive(true);
                    }
                }

                if (timelineDraggable.OnClickData == null) timelineDraggable.OnClickData = new UnityEvent<PointerEventData>();
                timelineDraggable.OnClickData.RemoveAllListeners();
                timelineDraggable.OnClickData.AddListener(ClickTimeline);
            }

            void RefreshLocalTimeline()
            {
                if (timelineLocalObj != null)
                {
                    CustomEditorUtils.SetComponentTextByName(timelineLocalObj, str_header, $"{source.DisplayName} (Target)");

                    timelineLocalInnerObj = timelineLocalObj.FindDeepChildLiberal("inner");
                    if (timelineLocalInnerObj != null)
                    {
                        timelineLocalInnerRT = (RectTransform)timelineLocalInnerObj; 

                        var ancMax = timelineLocalInnerRT.anchorMax;
                        ancMax.x = Mathf.Min(1f, retimeObj.lengthScale); 
                        timelineLocalInnerRT.anchorMax = ancMax;
                        var sd = timelineLocalInnerRT.sizeDelta;
                        sd.x = 0;
                        timelineLocalInnerRT.sizeDelta = sd;

                        var playbackPosObj = timelineLocalInnerObj.FindDeepChildLiberal("playbackPosition");
                        RectTransform playbackPosRT = null;
                        if (playbackPosObj != null)
                        {
                            if (getPlaybackPosition != null)
                            {
                                if (!playbackPosObj.gameObject.activeSelf) playbackPosObj.gameObject.SetActive(true);

                                playbackPosRT = playbackPosObj.GetComponent<RectTransform>();
                                if (playbackPosRT.parent != timelineLocalInnerRT)
                                {
                                    playbackPosRT.SetParent(timelineLocalInnerRT, true);
                                }

                                float x = Mathf.Clamp01(getPlaybackPosition() / retimeObj.targetAnimationLength);
                                playbackPosRT.anchorMin = new Vector2(x, 0f);
                                playbackPosRT.anchorMax = new Vector2(x, 1f);

                                var ap = playbackPosRT.anchoredPosition;
                                ap.x = 0; 
                                playbackPosRT.anchoredPosition = ap;
                            }
                            else
                            {
                                playbackPosObj.gameObject.SetActive(false);
                            }
                        }

                        var clickableImg = timelineLocalInnerObj.GetComponentInChildren<Image>(true);
                        if (clickableImg != null)
                        {
                            var draggable = clickableImg.gameObject.AddOrGetComponent<UIDraggable>();
                            draggable.freeze = true;
                            draggable.dragMouseButtonMask = MouseButtonMask.LeftMouseButton;

                            var draggableRT = draggable.GetComponent<RectTransform>();
                            var draggableCanvas = draggable.GetComponentInParent<Canvas>(true);

                            if (draggable.OnDragStart == null) draggable.OnDragStart = new UnityEvent();
                            draggable.OnDragStart.RemoveAllListeners();
                            if (draggable.OnDragStep == null) draggable.OnDragStep = new UnityEvent();
                            draggable.OnDragStep.RemoveAllListeners();

                            void Drag()
                            {
                                draggableRT.GetLocalCorners(fourCornersArray);
                                Vector2 min = new Vector2(Mathf.Min(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Min(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                                Vector2 max = new Vector2(Mathf.Max(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Max(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                                Vector2 range = max - min;
                                if (range.x != 0)
                                {
                                    Vector3 cursorPos = draggableRT.InverseTransformPoint(draggableCanvas.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(draggableCanvas, CursorProxy.ScreenPosition)));
                                    float posInContainer = Mathf.Clamp01((cursorPos.x - min.x) / range.x);

                                    if (playbackPosRT != null)
                                    {
                                        playbackPosRT.anchorMin = new Vector2(posInContainer, 0f);
                                        playbackPosRT.anchorMax = new Vector2(posInContainer, 1f);

                                        var ap = playbackPosRT.anchoredPosition;
                                        ap.x = 0;
                                        playbackPosRT.anchoredPosition = ap;
                                    }

                                    localTimelinePos = retimeObj.targetAnimationLength * Maths.wrap(posInContainer + retimeObj.startTimeRemap, 1f); 
                                    onScrub(source.rawAnimation, localTimelinePos); 
                                }
                            }

                            draggable.OnDragStart.AddListener(Drag);
                            draggable.OnDragStep.AddListener(Drag);

                            SetupMarkerCreation(timelineLocalInnerRT, draggableCanvas, draggable, playbackPosRT, Drag, false);
                        }
                    }
                }
            }

            void RefreshReferenceTimeline()
            {
                if (timelineReferenceObj != null)
                { 
                    CustomEditorUtils.SetComponentTextByName(timelineReferenceObj, str_header, referenceAnim == null ? "Reference" : $"{referenceAnim.Name} (Reference)"); 

                    timelineReferenceInnerObj = timelineReferenceObj.FindDeepChildLiberal("inner");
                    if (timelineReferenceInnerObj != null)
                    {
                        timelineReferenceInnerRT = (RectTransform)timelineReferenceInnerObj; 

                        var ancMax = timelineReferenceInnerRT.anchorMax;
                        ancMax.x = 1f / Mathf.Max(1f, retimeObj.lengthScale); 
                        timelineReferenceInnerRT.anchorMax = ancMax;
                        var sd = timelineReferenceInnerRT.sizeDelta;
                        sd.x = 0;
                        timelineReferenceInnerRT.sizeDelta = sd;

                        var playbackPosObj = timelineReferenceInnerObj.FindDeepChildLiberal("playbackPosition");
                        RectTransform playbackPosRT = null;
                        if (playbackPosObj != null)
                        {
                            if (getPlaybackPosition != null)
                            {
                                if (!playbackPosObj.gameObject.activeSelf) playbackPosObj.gameObject.SetActive(true);

                                playbackPosRT = playbackPosObj.GetComponent<RectTransform>();
                                if (playbackPosRT.parent != timelineReferenceInnerRT)
                                {
                                    playbackPosRT.SetParent(timelineReferenceInnerRT, true);
                                }

                                float x = Mathf.Clamp01(getPlaybackPosition() / retimeObj.referenceAnimationLength);
                                playbackPosRT.anchorMin = new Vector2(x, 0f);
                                playbackPosRT.anchorMax = new Vector2(x, 1f);

                                var ap = playbackPosRT.anchoredPosition;
                                ap.x = 0;
                                playbackPosRT.anchoredPosition = ap;
                            } 
                            else
                            {
                                playbackPosObj.gameObject.SetActive(false);
                            }
                        }

                        var clickableImg = timelineReferenceInnerObj.GetComponentInChildren<Image>(true);
                        if (clickableImg != null)
                        {
                            var draggable = clickableImg.gameObject.AddOrGetComponent<UIDraggable>();
                            draggable.freeze = true;
                            draggable.dragMouseButtonMask = MouseButtonMask.LeftMouseButton;

                            var draggableRT = draggable.GetComponent<RectTransform>();
                            var draggableCanvas = draggable.GetComponentInParent<Canvas>(true);

                            if (draggable.OnDragStart == null) draggable.OnDragStart = new UnityEvent();
                            draggable.OnDragStart.RemoveAllListeners();
                            if (draggable.OnDragStep == null) draggable.OnDragStep = new UnityEvent();
                            draggable.OnDragStep.RemoveAllListeners();

                            void Drag()
                            {
                                draggableRT.GetLocalCorners(fourCornersArray);
                                Vector2 min = new Vector2(Mathf.Min(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Min(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                                Vector2 max = new Vector2(Mathf.Max(fourCornersArray[0].x, fourCornersArray[1].x, fourCornersArray[2].x, fourCornersArray[3].x), Mathf.Max(fourCornersArray[0].y, fourCornersArray[1].y, fourCornersArray[2].y, fourCornersArray[3].y));
                                Vector2 range = max - min;
                                if (range.x != 0)
                                {
                                    Vector3 cursorPos = draggableRT.InverseTransformPoint(draggableCanvas.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(draggableCanvas, CursorProxy.ScreenPosition)));
                                    float posInContainer = Mathf.Clamp01((cursorPos.x - min.x) / range.x);

                                    if (playbackPosRT != null)
                                    {
                                        playbackPosRT.anchorMin = new Vector2(posInContainer, 0f);
                                        playbackPosRT.anchorMax = new Vector2(posInContainer, 1f); 

                                        var ap = playbackPosRT.anchoredPosition;
                                        ap.x = 0;
                                        playbackPosRT.anchoredPosition = ap; 
                                    }

                                    if (referenceAnim != null) onScrub(referenceAnim, retimeObj.referenceAnimationLength * posInContainer);
                                }
                            }

                            draggable.OnDragStart.AddListener(Drag);
                            draggable.OnDragStep.AddListener(Drag);

                            SetupMarkerCreation(timelineReferenceInnerRT, draggableCanvas, draggable, playbackPosRT, Drag, true); 
                        }
                    }

                    var blockerObj = timelineReferenceObj.FindDeepChildLiberal("blocker");  
                    if (blockerObj != null)
                    {
                        if (referenceAnim == null)
                        {
                            blockerObj.gameObject.SetActive(true);
                            CustomEditorUtils.SetButtonOnClickActionByName(blockerObj, "addReference", () =>
                            {
                                OpenBrowseSessionAnimationsWindow(animationSelectionWindow, session, (CustomAnimation selection) =>
                                {
                                    animationSelectionWindow.gameObject.SetActive(false); 

                                    referenceAnim = ReferenceEquals(targetSource.rawAnimation, selection) ? null : selection;
                                    retimeObj.referenceAnimationLength = referenceAnim == null ? retimeObj.targetAnimationLength : referenceAnim.LengthInSeconds; 
                                    RefreshReferenceTimeline();
                                    RefreshLengthScaleInput();
                                }, $"SELECT REFERENCE ANIMATION", true);   
                            });
                        }
                        else
                        {
                            blockerObj.gameObject.SetActive(false);
                        }
                    }

                    CustomEditorUtils.SetButtonOnClickActionByName(timelineReferenceObj, str_remove, () =>
                    {
                        referenceAnim = null;
                        RefreshReferenceTimeline();  
                    });
                }
            }

            void SetStartTimeRemap(float value)
            {
                float prevStartTime = retimeObj.startTimeRemap;
                retimeObj.startTimeRemap = value;

                if (retimeObj.markers != null)
                {
                    foreach (var marker in retimeObj.markers)
                    {
                        marker.targetPos = Maths.wrap(marker.targetPos + (prevStartTime - retimeObj.startTimeRemap) * retimeObj.targetAnimationLength, retimeObj.targetAnimationLength);
                    }
                }

                RefreshMarkers();
                RefreshStartTimeInput();
            }

            void RefreshStartTimeInput()
            {
                if (optionsObj != null)
                {
                    var sliderObj = optionsObj.FindDeepChildLiberal("startTimeSlider");
                    Slider slider = null;
                    if (sliderObj != null)
                    {
                        slider = sliderObj.GetComponent<Slider>();
                        if (slider != null)
                        {
                            slider.minValue = 0f;
                            slider.maxValue = 1f;

                            if (slider.onValueChanged == null) slider.onValueChanged = new Slider.SliderEvent();
                            slider.onValueChanged.RemoveAllListeners();
                            slider.onValueChanged.AddListener(SetStartTimeRemap);

                            slider.SetValueWithoutNotify(retimeObj.startTimeRemap);  
                        }
                    }

                    CustomEditorUtils.SetInputFieldOnEndEditActionByName(optionsObj, "startTime", (string val) =>
                    {
                        if (float.TryParse(val, out var res))
                        {
                            SetStartTimeRemap(Mathf.Clamp01(res / retimeObj.targetAnimationLength)); 
                        } 
                        else
                        {
                            RefreshStartTimeInput();
                        }
                    });
                    CustomEditorUtils.SetInputFieldTextByName(optionsObj, "startTime", (retimeObj.startTimeRemap * retimeObj.targetAnimationLength).ToString("0.0000"));

                    CustomEditorUtils.SetButtonOnClickActionByName(optionsObj, "startTimeCopy", () =>
                    {
                        SetStartTimeRemap(localTimelinePos / retimeObj.targetAnimationLength);  
                    });
                }
            }

            void RefreshLengthScaleInput()
            {
                if (optionsObj != null)
                {
                    CustomEditorUtils.SetInputFieldOnEndEditActionByName(optionsObj, "lengthScale", (string val) =>
                    {
                        if (float.TryParse(val, out var res))
                        {
                            var prev = retimeObj.lengthScale;
                            retimeObj.lengthScale = res;
                            if (retimeObj.lengthScale <= 0) retimeObj.lengthScale = 1f; 

                            if (retimeObj.lengthScale != prev)
                            {
                                RefreshLocalTimeline(); 
                                RefreshReferenceTimeline();
                            }
                        }

                        RefreshLengthScaleInput();
                    });
                    CustomEditorUtils.SetInputFieldTextByName(optionsObj, "lengthScale", retimeObj.lengthScale.ToString());

                    CustomEditorUtils.SetComponentTextByName(optionsObj, "LengthDisplay", $"[{(retimeObj.referenceAnimationLength * retimeObj.lengthScale).ToString("0.00")} seconds]"); 
                }
            }
            
            retimeObj.rootBoneName = animatable.animator == null ? null : (animatable.animator.RootBone == null ? (animatable.animator.avatar == null ? null : animatable.animator.avatar.RootBone) : animatable.animator.RootBone.name);
            void RefreshRootDataRebuilding()
            {
                if (optionsObj != null)
                {
                    var rebuildRootPosObj = optionsObj.FindDeepChildLiberal("rebuildRootPosition");
                    if (rebuildRootPosObj != null)
                    {
                        var toggle = rebuildRootPosObj.gameObject.GetComponentInChildren<Toggle>(true);
                        if (toggle != null)
                        {
                            toggle.isOn = retimeObj.rebuildRootPosition;
                            if (toggle.onValueChanged == null) toggle.onValueChanged = new Toggle.ToggleEvent();
                            toggle.onValueChanged.RemoveAllListeners();
                            toggle.onValueChanged.AddListener((bool value) =>
                            {
                                retimeObj.rebuildRootPosition = value;
                            });
                        }
                    }

                    var rebuildRootRotObj = optionsObj.FindDeepChildLiberal("rebuildRootRotation");
                    if (rebuildRootRotObj != null)
                    {
                        var toggle = rebuildRootRotObj.gameObject.GetComponentInChildren<Toggle>(true);
                        if (toggle != null)
                        {
                            toggle.isOn = retimeObj.rebuildRootRotation;
                            if (toggle.onValueChanged == null) toggle.onValueChanged = new Toggle.ToggleEvent();
                            toggle.onValueChanged.RemoveAllListeners();
                            toggle.onValueChanged.AddListener((bool value) =>
                            {
                                retimeObj.rebuildRootRotation = value;
                            });
                        }
                    }

                    var rootBoneDropdownObj = optionsObj.FindActiveDeepChildLiberal("rootBone");
                    if (rootBoneDropdownObj != null)
                    {
                        var dropdown = rootBoneDropdownObj.GetComponentInChildren<UIDynamicDropdown>(true); 
                        if (dropdown != null)
                        {
                            dropdown.ClearMenuItems();
                            if (animatable != null && animatable.animator != null && animatable.animator.Bones != null)
                            {
                                var bones = animatable.animator.Bones.bones;

                                if (bones != null)
                                {
                                    if (string.IsNullOrWhiteSpace(retimeObj.rootBoneName)) retimeObj.rootBoneName = bones[0] == null ? string.Empty : bones[0].name; 

                                    for (int i = 0; i < bones.Length; i++)
                                    {
                                        var bone = bones[i];
                                        if (bone == null) continue;

                                        dropdown.CreateNewMenuItem(bone.name, true, true, null);
                                    }
                                }
                            }
                            
                            if (retimeObj.rootBoneName != null) dropdown.SetSelectionText(retimeObj.rootBoneName, false);
                            if (dropdown.OnSelectionChanged == null) dropdown.OnSelectionChanged = new UnityEvent<string>();
                            dropdown.OnSelectionChanged.RemoveAllListeners();
                            dropdown.OnSelectionChanged.AddListener((string value) =>
                            {
                                retimeObj.rootBoneName = value;
                            });
                        }
                    }
                }
            }

            RefreshLocalTimeline();
            RefreshReferenceTimeline();
            RefreshStartTimeInput();
            RefreshLengthScaleInput();
            RefreshRootDataRebuilding();

            void OnClose()
            {
                if (localMarkersPool != null) localMarkersPool.ReleaseAllClaims();
                if (referenceMarkersPool != null) referenceMarkersPool.ReleaseAllClaims();

                if (animationRetimingWindow != null) animationRetimingWindow.gameObject.SetActive(false); 
            }

            void OnApply()
            {
                OnClose();

                float origAnimLength = source.rawAnimation.LengthInSeconds;
                if (retimeObj != null) retimeObj.Apply(); 

                bool preserveTimeCurve = true;
                if (optionsObj != null)
                {
                    var ptcObj = optionsObj.FindActiveDeepChildLiberal("preserveTimeCurve");
                    if (ptcObj != null)
                    {
                        var toggle = ptcObj.gameObject.GetComponentInChildren<Toggle>(true);
                        if (toggle != null) preserveTimeCurve = toggle.isOn;
                    }
                }

                if (!preserveTimeCurve)
                {
                    source.rawAnimation.timeCurve = referenceAnim == null ? null : (referenceAnim.timeCurve == null ? null : referenceAnim.timeCurve.Duplicate()); 
                }

                float newAnimLength = source.rawAnimation.LengthInSeconds;
                float expectedLength = origAnimLength > 0 ? (source.timelineLength * (newAnimLength / origAnimLength)) : newAnimLength;

                if (float.IsNaN(expectedLength) || float.IsInfinity(expectedLength) || expectedLength <= 0)
                {
                    Debug.LogWarning($"Invalid timeline length {expectedLength} ... resetting to 1.0");  
                    expectedLength = 1f; 
                }
                
                source.timelineLength = expectedLength; 
                source.MarkAsDirty();

                onApply?.Invoke(); 
            }

            var popup = animationRetimingWindow.GetComponentInChildren<UIPopup>(true);
            if (popup != null)
            {
                if (popup.OnClose == null) popup.OnClose = new UnityEvent();
                popup.OnClose.RemoveAllListeners();
                popup.OnClose.AddListener(OnClose); 
            }

            if (optionsObj != null)
            {
                CustomEditorUtils.SetButtonOnClickActionByName(optionsObj, "cancel", () =>
                {
                    OnClose();
                    onCancel?.Invoke();
                });
                CustomEditorUtils.SetButtonOnClickActionByName(optionsObj, "apply", OnApply); 
            }
        }

        public void StartRetimingActiveSource() => StartRetimingAnimation(CurrentSource, true); 
        protected void StartRetimingAnimation(AnimationSource source, bool undoable)
        {
            var sesh = CurrentSession;
            if (source == null || sesh == null) return;

            var revertible = new UndoableStartRetimingAnimation(this, source, source.State, PlaybackMode, IsUsingTimeCurve, CurrentSession.activeObjectIndex, ActiveAnimatable.editIndex);
            if (undoable) RecordRevertibleAction(revertible);

            OpenAnimationRetimingWindow(source, 
            () =>
            {
                if (sesh.importedObjects != null)
                {
                    for(int a = 0; a < sesh.importedObjects.Count; a++)
                    {
                        var obj = sesh.importedObjects[a];
                        if (obj == null || obj.animationBank == null) continue;

                        bool flag = false;
                        for(int b = 0; b < obj.animationBank.Count; b++)
                        {
                            var anim = obj.animationBank[b];
                            if (anim == null || !ReferenceEquals(anim, source)) continue;

                            sesh.SetActiveObject(this, a);
                            obj.SetCurrentlyEditedSource(this, b, false);   

                            flag = true;
                        }

                        if (flag) break;
                    }
                }

                RecordRevertibleAction(new UndoableApplyRetimingToAnimation(this, source, revertible.state, source.State, sesh.activeObjectIndex, ActiveAnimatable.editIndex));
            }, 

            null,  
            
            (CustomAnimation anim, float time) =>
            {
                if (anim == null) return;

                var sesh = CurrentSession;
                if (sesh == null || sesh.importedObjects == null) return; 

                if (PlaybackMode != PlayMode.Active_Only) SetPlaybackMode(PlayMode.Active_Only, false);

                for(int a = 0; a < sesh.importedObjects.Count; a++)
                {
                    var obj = sesh.importedObjects[a];
                    if (obj == null || obj.animationBank == null) continue;

                    bool flag = false;
                    for(int b = 0; b < obj.animationBank.Count; b++)
                    {
                        var source_ = obj.animationBank[b];
                        if (source == null) continue;;

                        if (ReferenceEquals(anim, source_.rawAnimation))
                        {
                            flag = true;

                            if (sesh.activeObjectIndex != a) SetActiveObject(a, true, true, true);
                            if (obj.editIndex != b) obj.SetCurrentlyEditedSource(this, b, false);  

                            break;
                        }
                    }

                    if (flag) break;
                }
                
                SetUseTimeCurve(false, false);
                PlaySnapshot(time, true, 0.3f, false);  
            });
        }
        public struct UndoableStartRetimingAnimation : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public AnimationSource source;
            public AnimationSource.StateData state;

            public PlayMode playbackMode;
            public bool timeCurveState;
            public int activeObject;
            public int activeSource;

            public UndoableStartRetimingAnimation(AnimationEditor editor, AnimationSource source, AnimationSource.StateData state, PlayMode playbackMode, bool timeCurveState, int activeObject, int activeSource)
            {
                this.editor = editor;
                this.source = source;
                this.state = source.State;
                this.playbackMode = playbackMode;
                this.timeCurveState = timeCurveState;
                this.activeObject = activeObject;
                this.activeSource = activeSource;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetPlaybackMode(playbackMode, false);
                editor.SetUseTimeCurve(timeCurveState, false);
                editor.SetActiveObject(activeObject);
                editor.ActiveAnimatable.SetCurrentlyEditedSource(editor, activeSource, false); 

                if (source != null)
                {
                    source.State = state;
                    editor.StartRetimingAnimation(source, false);
                }
            }

            public void Revert()
            {
                if (editor == null) return;
                if (editor.animationRetimingWindow != null) editor.animationRetimingWindow.gameObject.SetActive(false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public struct UndoableApplyRetimingToAnimation : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => false;

            public AnimationEditor editor;
            public AnimationSource source;
            public AnimationSource.StateData oldState;
            public AnimationSource.StateData newState;

            public int activeObject;
            public int activeSource;

            public UndoableApplyRetimingToAnimation(AnimationEditor editor, AnimationSource source, AnimationSource.StateData oldState, AnimationSource.StateData newState, int activeObject, int activeSource)
            {
                this.editor = editor;
                this.source = source;

                this.oldState = oldState;
                this.newState = newState;

                this.activeObject = activeObject;
                this.activeSource = activeSource;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                if (source != null) source.State = newState; 

                editor.SetActiveObject(activeObject);
                editor.ActiveAnimatable.SetCurrentlyEditedSource(editor, activeSource, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                if (source != null) source.State = oldState;
            }

            public void Perpetuate() { }
            public void PerpetuateUndo() { }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public RectTransform offsetAnimationWindow;

        [Serializable]
        public class OffsetAnimationModule
        {
            public RootRotationBehaviour rootBehaviour = RootRotationBehaviour.None;

            public Vector3 worldOffset;
            public Vector3 worldRotationEuler;

            public Quaternion WorldRotation => Quaternion.Euler(worldRotationEuler);
        }

        public void OpenOffsetAnimationWindow() => OpenOffsetAnimationWindow(null, null);
        public void OpenOffsetAnimationWindow(VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel) => OpenOffsetAnimationWindow(offsetAnimationWindow, CurrentSource, onApply, onCancel);
        public void OpenOffsetAnimationWindow(RectTransform offsetAnimationWindow, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel)
        {
            if (offsetAnimationWindow == null) return;

            offsetAnimationWindow.gameObject.SetActive(source != null);
            if (source == null) return;
            offsetAnimationWindow.SetAsLastSibling();

            RefreshOffsetAnimationWindow(offsetAnimationWindow, source, onApply, onCancel);
        }

        private readonly OffsetAnimationModule offsetAnimationModule = new OffsetAnimationModule();
        public void RefreshOffsetAnimationWindow(VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel) => RefreshOffsetAnimationWindow(offsetAnimationWindow, CurrentSource, onApply, onCancel);
        public void RefreshOffsetAnimationWindow(RectTransform offsetAnimationWindow, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel)
        {
            if (offsetAnimationWindow == null || source == null || source.rawAnimation == null || !offsetAnimationWindow.gameObject.activeSelf) return;

            CustomEditorUtils.SetComponentTextByName(offsetAnimationWindow, str_title, $"OFFSET/ROTATE {source.DisplayName}");

            Transform optionsObj = offsetAnimationWindow.FindDeepChildLiberal("options");
            if (optionsObj != null)
            {
                // The root behaviour enum is edited via three toggles that together map onto its five values:
                // - offsetRoot: root owns position (Position / PositionRotated / PositionRotation)
                // - rotateRootRotation: root owns rotation (Rotation / PositionRotation); if false, children own rotation instead
                // - rotateRootPosition: only meaningful when the root owns position but not rotation - rotates the root's
                //   existing position data in place (Position -> PositionRotated)
                bool IncludesPosition(RootRotationBehaviour b) => b == RootRotationBehaviour.Position ||  b == RootRotationBehaviour.PositionOffsetAndRotated;
                bool IncludesRotation(RootRotationBehaviour b) => b == RootRotationBehaviour.Rotation || b == RootRotationBehaviour.PositionRotation;
                bool RotatesPositionData(RootRotationBehaviour b) => b == RootRotationBehaviour.PositionRotated || b == RootRotationBehaviour.PositionRotation || b == RootRotationBehaviour.PositionOffsetAndRotated;

                RootRotationBehaviour ComposeBehaviour(bool includesPosition, bool includesRotation, bool rotatesPositionData)
                {
                    if (includesPosition && includesRotation) return RootRotationBehaviour.PositionRotation;
                    if (includesRotation) return RootRotationBehaviour.Rotation;
                    if (includesPosition) return rotatesPositionData ? RootRotationBehaviour.PositionOffsetAndRotated : RootRotationBehaviour.Position;
                    return rotatesPositionData ? RootRotationBehaviour.PositionRotated : RootRotationBehaviour.None; 
                }

                void RefreshRootBehaviourToggle(string fieldName, Func<RootRotationBehaviour, bool> getValue, Func<RootRotationBehaviour, bool, RootRotationBehaviour> withValue) 
                {
                    var toggleObj = optionsObj.FindDeepChildLiberal(fieldName);
                    if (toggleObj == null) return;

                    var toggle = toggleObj.gameObject.GetComponentInChildren<Toggle>(true);
                    if (toggle == null) return;

                    toggle.isOn = getValue(offsetAnimationModule.rootBehaviour);
                    if (toggle.onValueChanged == null) toggle.onValueChanged = new Toggle.ToggleEvent(); 
                    toggle.onValueChanged.RemoveAllListeners();
                    toggle.onValueChanged.AddListener((bool value) => offsetAnimationModule.rootBehaviour = withValue(offsetAnimationModule.rootBehaviour, value));
                }

                RefreshRootBehaviourToggle("offsetRoot", IncludesPosition, (b, v) => ComposeBehaviour(v, IncludesRotation(b), RotatesPositionData(b)));
                RefreshRootBehaviourToggle("rotateRootRotation", IncludesRotation, (b, v) => ComposeBehaviour(IncludesPosition(b), v, RotatesPositionData(b)));
                RefreshRootBehaviourToggle("rotateRootPosition", RotatesPositionData, (b, v) => ComposeBehaviour(IncludesPosition(b), IncludesRotation(b), v));  


                void RefreshFloatField(string fieldName, float value, Action<float> setter)
                {
                    CustomEditorUtils.SetInputFieldOnEndEditActionByName(optionsObj, fieldName, (string val) =>
                    {
                        if (float.TryParse(val, out var res)) setter(res);
                        //RefreshFloatField(fieldName, value, setter);
                    });
                    //CustomEditorUtils.SetInputFieldTextByName(optionsObj, fieldName, value.ToString("0.0000"));  
                }

                RefreshFloatField("offsetX", offsetAnimationModule.worldOffset.x, (float v) => { var o = offsetAnimationModule.worldOffset; o.x = v; offsetAnimationModule.worldOffset = o; });
                RefreshFloatField("offsetY", offsetAnimationModule.worldOffset.y, (float v) => { var o = offsetAnimationModule.worldOffset; o.y = v; offsetAnimationModule.worldOffset = o; });
                RefreshFloatField("offsetZ", offsetAnimationModule.worldOffset.z, (float v) => { var o = offsetAnimationModule.worldOffset; o.z = v; offsetAnimationModule.worldOffset = o; });

                RefreshFloatField("rotationX", offsetAnimationModule.worldRotationEuler.x, (float v) => { var o = offsetAnimationModule.worldRotationEuler; o.x = v; offsetAnimationModule.worldRotationEuler = o; });
                RefreshFloatField("rotationY", offsetAnimationModule.worldRotationEuler.y, (float v) => { var o = offsetAnimationModule.worldRotationEuler; o.y = v; offsetAnimationModule.worldRotationEuler = o; });
                RefreshFloatField("rotationZ", offsetAnimationModule.worldRotationEuler.z, (float v) => { var o = offsetAnimationModule.worldRotationEuler; o.z = v; offsetAnimationModule.worldRotationEuler = o; });
                
                CustomEditorUtils.SetButtonOnClickActionByName(optionsObj, "apply", () =>
                {
                    OffsetAnimation(offsetAnimationModule.worldOffset, offsetAnimationModule.WorldRotation, offsetAnimationModule.rootBehaviour);
                    offsetAnimationWindow.gameObject.SetActive(false);
                    onApply?.Invoke();
                });

                CustomEditorUtils.SetButtonOnClickActionByName(optionsObj, "cancel", () =>
                {
                    offsetAnimationWindow.gameObject.SetActive(false);
                    onCancel?.Invoke();
                });
            }
        }

        #region Bake Root Motion

        public RectTransform bakeRootMotionWindow;
        public RectTransform boneSelectWindow;

        [Serializable]
        public class BakeRootMotionModule
        {
            public string targetRootBone;
            public Swole.ModelEditor.RootMotionPositionMode rootMotionPositionMode;
            public bool additive = false; // When false, the root bone's existing curves are discarded and replaced by the bake

            public List<string> referencePositionBones = new List<string>();
            public List<string> referenceRotationBones = new List<string>();
        }

        private readonly BakeRootMotionModule bakeRootMotionModule = new BakeRootMotionModule();

        public void OpenBoneSelectWindow(IEnumerable<string> bones, Action<string> callback) => OpenBoneSelectWindow(boneSelectWindow, bones, callback);
        public void OpenBoneSelectWindow(RectTransform boneSelectWindow, IEnumerable<string> bones, Action<string> callback)
        {
            if (boneSelectWindow == null) return;

            UIPopup popup = boneSelectWindow.GetComponentInChildren<UIPopup>(true);

            boneSelectWindow.gameObject.SetActive(true);
            boneSelectWindow.SetAsLastSibling();
            if (popup != null) popup.Elevate();

            var list = boneSelectWindow.gameObject.GetComponentInChildren<UIRecyclingList>(true);
            if (list == null) return;

            list.Clear();

            if (bones != null)
            {
                foreach (var bone in bones)
                {
                    if (string.IsNullOrWhiteSpace(bone)) continue;

                    list.AddNewMember(bone, () =>
                    {
                        boneSelectWindow.gameObject.SetActive(false);
                        callback?.Invoke(bone);
                    });
                }

                list.Refresh();
            }
        }

        public void OpenBakeRootMotionWindow() => OpenBakeRootMotionWindow(null, null);
        public void OpenBakeRootMotionWindow(VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel) => OpenBakeRootMotionWindow(bakeRootMotionWindow, CurrentSource, onApply, onCancel);
        public void OpenBakeRootMotionWindow(RectTransform bakeRootMotionWindow, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel)
        {
            if (bakeRootMotionWindow == null) return;

            bakeRootMotionWindow.gameObject.SetActive(source != null);
            if (source == null) return;
            bakeRootMotionWindow.SetAsLastSibling();

            RefreshBakeRootMotionWindow(bakeRootMotionWindow, source, onApply, onCancel);
        }

        public void RefreshBakeRootMotionWindow(VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel) => RefreshBakeRootMotionWindow(bakeRootMotionWindow, CurrentSource, onApply, onCancel);
        public void RefreshBakeRootMotionWindow(RectTransform bakeRootMotionWindow, AnimationSource source, VoidParameterlessDelegate onApply, VoidParameterlessDelegate onCancel)
        {
            if (bakeRootMotionWindow == null || source == null || source.rawAnimation == null || !bakeRootMotionWindow.gameObject.activeSelf) return;

            CustomEditorUtils.SetComponentTextByName(bakeRootMotionWindow, str_title, $"BAKE ROOT MOTION {source.DisplayName}");

            var animator = ActiveAnimator;

            var targetRootBoneObj = bakeRootMotionWindow.FindDeepChildLiberal("rootBone");
            if (targetRootBoneObj != null)
            {
                CustomEditorUtils.SetComponentText(targetRootBoneObj, string.IsNullOrWhiteSpace(bakeRootMotionModule.targetRootBone) && animator != null && animator.RootBoneUnity != null ? animator.RootBoneUnity.name : bakeRootMotionModule.targetRootBone);
                CustomEditorUtils.SetButtonOnClickAction(targetRootBoneObj, () =>
                {
                    if (animator != null && animator.Bones != null && animator.Bones.bones != null)
                    {
                        OpenBoneSelectWindow(BonesToNames(animator.Bones.bones), (string boneName) =>
                        {
                            bakeRootMotionModule.targetRootBone = boneName;
                            RefreshBakeRootMotionWindow(bakeRootMotionWindow, source, onApply, onCancel);
                        });
                    }
                });
            }

            var rootPositionModeObj = bakeRootMotionWindow.FindDeepChildLiberal("rootPositionMode");
            if (rootPositionModeObj != null)
            {
                var dropdown = rootPositionModeObj.GetComponentInChildren<UIDynamicDropdown>(true);
                if (dropdown != null)
                {
                    dropdown.ClearMenuItems();
                    foreach (var mode in Enum.GetNames(typeof(Swole.ModelEditor.RootMotionPositionMode)))
                    {
                        dropdown.CreateNewMenuItem(mode);
                    }

                    if (dropdown.OnSelectionChanged == null) dropdown.OnSelectionChanged = new UnityEvent<string>();
                    dropdown.OnSelectionChanged.RemoveAllListeners();
                    dropdown.SetSelectionText(bakeRootMotionModule.rootMotionPositionMode.ToString(), false);
                    dropdown.OnSelectionChanged.AddListener((string selection) =>
                    {
                        if (Enum.TryParse<Swole.ModelEditor.RootMotionPositionMode>(selection, true, out var result))
                        {
                            bakeRootMotionModule.rootMotionPositionMode = result;
                        }
                    });
                }
            }

            var additiveObj = bakeRootMotionWindow.FindDeepChildLiberal("additive");
            if (additiveObj != null)
            {
                var toggle = additiveObj.GetComponentInChildren<Toggle>(true);
                if (toggle != null)
                {
                    toggle.onValueChanged.RemoveAllListeners();
                    toggle.SetIsOnWithoutNotify(bakeRootMotionModule.additive);
                    toggle.onValueChanged.AddListener((bool value) => bakeRootMotionModule.additive = value);
                }
            }

            void RefreshBoneList(string childName, List<string> bonesList)
            {
                var boneListObj = bakeRootMotionWindow.FindDeepChildLiberal(childName);
                if (boneListObj == null) return;

                var list = boneListObj.GetComponentInChildren<UIRecyclingList>(true);
                if (list == null) return;

                list.Clear();

                CustomEditorUtils.SetButtonOnClickActionByName(boneListObj, "addBone", () =>
                {
                    if (animator != null && animator.Bones != null && animator.Bones.bones != null)
                    {
                        OpenBoneSelectWindow(BonesToNames(animator.Bones.bones), (string boneName) =>
                        {
                            if (bonesList == null) return;
                            bonesList.Add(boneName);
                            RefreshBakeRootMotionWindow(bakeRootMotionWindow, source, onApply, onCancel);
                        });
                    }
                });

                if (bonesList != null)
                {
                    foreach (var bone in bonesList)
                    {
                        if (string.IsNullOrWhiteSpace(bone)) continue;

                        list.AddNewMember(bone, null, false, (UIRecyclingList.MemberData memberData, GameObject instance) =>
                        {
                            CustomEditorUtils.SetButtonOnClickActionByName(instance, "remove", () =>
                            {
                                bonesList.Remove(bone);
                                RefreshBakeRootMotionWindow(bakeRootMotionWindow, source, onApply, onCancel);
                            });
                        });
                    }

                    list.Refresh();
                }
            }

            RefreshBoneList("rootPositionBones", bakeRootMotionModule.referencePositionBones);
            RefreshBoneList("rootRotationBones", bakeRootMotionModule.referenceRotationBones);

            CustomEditorUtils.SetButtonOnClickActionByName(bakeRootMotionWindow, "apply", () =>
            {
                BakeRootMotion(bakeRootMotionModule.targetRootBone, bakeRootMotionModule.rootMotionPositionMode, bakeRootMotionModule.referencePositionBones, bakeRootMotionModule.referenceRotationBones, bakeRootMotionModule.additive);
                bakeRootMotionWindow.gameObject.SetActive(false);
                onApply?.Invoke();
            });

            CustomEditorUtils.SetButtonOnClickActionByName(bakeRootMotionWindow, "cancel", () =>
            {
                bakeRootMotionWindow.gameObject.SetActive(false);
                onCancel?.Invoke();
            });
        }

        private static IEnumerable<string> BonesToNames(IEnumerable<Transform> bones)
        {
            if (bones == null) yield break;
            foreach (var bone in bones) if (bone != null) yield return bone.name;
        }

        /// <summary>
        /// Bakes root motion directly into the animation's raw curves by reading the reference bones' animated local
        /// transforms (composed up the hierarchy through their animated ancestors) at every keyframe time they define,
        /// then writing the resulting masked world position/rotation into the root motion bone's own curves - all in a
        /// single pass, rather than sampling the animation frame-by-frame like ModelEditor's retargeting bake does.
        /// </summary>
        public void BakeRootMotion(string rootBoneName, Swole.ModelEditor.RootMotionPositionMode positionMode, List<string> referencePositionBones, List<string> referenceRotationBones, bool additive = false) =>
            BakeRootMotion(ActiveAnimator, CurrentSource, rootBoneName, positionMode, referencePositionBones, referenceRotationBones, additive);
        public void BakeRootMotion(CustomAnimator animator, AnimationSource source, string rootBoneName, Swole.ModelEditor.RootMotionPositionMode positionMode, List<string> referencePositionBones, List<string> referenceRotationBones, bool additive = false)
        {
            if (animator == null || source == null || source.rawAnimation == null) return;

            Transform rootBone = string.IsNullOrWhiteSpace(rootBoneName) ? animator.RootBoneUnity : animator.GetUnityBone(rootBoneName);
            if (rootBone == null || rootBone.parent == null) return;

            bool hasPositionRefs = referencePositionBones != null && referencePositionBones.Count > 0;
            bool hasRotationRefs = referenceRotationBones != null && referenceRotationBones.Count > 0;
            if (!hasPositionRefs && !hasRotationRefs) return;

            Pause();

            var animatable = ActiveAnimatable;
            var restPose = animatable == null ? null : animatable.RestPose;

            // Real (non-animated) world rotation of the root bone's parent - fixed reference frame used to convert
            // between the root's local space and world space.
            Quaternion rootParentWorldRotation = rootBone.parent.rotation;

            Vector3 verticalAxis = math.abs((float3)animator.transform.TransformDirection(animator.yawAxis));
            Vector3 forwardAxisWorld = math.abs((float3)animator.transform.TransformDirection(animator.forwardAxis));
            Vector3 sidewaysAxis = math.abs((float3)math.cross((float3)forwardAxisWorld, (float3)verticalAxis));

            Vector3 MaskWorldDelta(Vector3 delta)
            {
                switch (positionMode)
                {
                    case Swole.ModelEditor.RootMotionPositionMode.Planar:
                        return Vector3.ProjectOnPlane(delta, verticalAxis);
                    case Swole.ModelEditor.RootMotionPositionMode.Vertical:
                        return verticalAxis * Vector3.Dot(delta, verticalAxis);
                    case Swole.ModelEditor.RootMotionPositionMode.LeftRight:
                        return sidewaysAxis * Vector3.Dot(delta, sidewaysAxis);
                    case Swole.ModelEditor.RootMotionPositionMode.ForwardBack:
                        return forwardAxisWorld * Vector3.Dot(delta, forwardAxisWorld);
                    case Swole.ModelEditor.RootMotionPositionMode.LeftRightVertical:
                        return (sidewaysAxis * Vector3.Dot(delta, sidewaysAxis)) + (verticalAxis * Vector3.Dot(delta, verticalAxis));
                    case Swole.ModelEditor.RootMotionPositionMode.ForwardBackVertical:
                        return (forwardAxisWorld * Vector3.Dot(delta, forwardAxisWorld)) + (verticalAxis * Vector3.Dot(delta, verticalAxis));
                    default:
                        return delta;
                }
            }

            // Resolves a bone's local position/rotation at a given time from its raw transform curve, falling back to
            // its rest pose value when no curve/keyframes exist for that channel.
            bool ignoreRootCurves = false; // Only true while sampling the root's own base transform for a non-additive bake
            (Vector3 pos, Quaternion rot) SampleLocal(Transform bone, float time)
            {
                Vector3 defaultPos = Vector3.zero;
                Quaternion defaultRot = Quaternion.identity;
                var restFrame = AnimationUtils.GetPoseTransformFrame(bone.name, restPose);
                if (restFrame != null)
                {
                    defaultPos = restFrame.data.localPosition;
                    defaultRot = restFrame.data.localRotation;
                }

                Vector3 pos = defaultPos;
                Quaternion rot = defaultRot;
                if (source.rawAnimation.TryGetTransformCurve(bone.name, out var curve) && curve != null)
                {
                    if (ignoreRootCurves && bone == rootBone) return (pos, rot);

                    if (curve.localPositionCurveX != null && curve.localPositionCurveX.length > 0) pos.x = curve.localPositionCurveX.Evaluate(time);
                    if (curve.localPositionCurveY != null && curve.localPositionCurveY.length > 0) pos.y = curve.localPositionCurveY.Evaluate(time);
                    if (curve.localPositionCurveZ != null && curve.localPositionCurveZ.length > 0) pos.z = curve.localPositionCurveZ.Evaluate(time);

                    if (curve.localRotationCurveX != null && curve.localRotationCurveX.length > 0) rot.x = curve.localRotationCurveX.Evaluate(time);
                    if (curve.localRotationCurveY != null && curve.localRotationCurveY.length > 0) rot.y = curve.localRotationCurveY.Evaluate(time);
                    if (curve.localRotationCurveZ != null && curve.localRotationCurveZ.length > 0) rot.z = curve.localRotationCurveZ.Evaluate(time);
                    if (curve.localRotationCurveW != null && curve.localRotationCurveW.length > 0) rot.w = curve.localRotationCurveW.Evaluate(time);
                }

                return (pos, rot);
            }

            // Walks from the given bone up to (but not including) the root bone's parent, composing each ancestor's
            // sampled local transform into world space. The root bone's own baked motion is intentionally excluded
            // here - reference bones are read as if the root motion bone were still at its base (un-baked) transform,
            // exactly like ModelEditor resets the target to bind pose before evaluating reference bones each frame.
            (Vector3 pos, Quaternion rot) EvaluateWorldTransform(Transform bone, float time)
            {
                List<Transform> chain = new List<Transform>();
                Transform current = bone;
                while (current != null)
                {
                    chain.Add(current);
                    if (current == rootBone) break;
                    current = current.parent;
                }

                Vector3 worldPos = rootBone.parent.position;
                Quaternion worldRot = rootParentWorldRotation;
                for (int a = chain.Count - 1; a >= 0; a--)
                {
                    var (localPos, localRot) = SampleLocal(chain[a], time);
                    worldPos += worldRot * localPos;
                    worldRot = worldRot * localRot;
                }

                return (worldPos, worldRot);
            }

            List<Transform> positionRefTransforms = new List<Transform>();
            if (referencePositionBones != null)
            {
                foreach (var boneName in referencePositionBones)
                {
                    if (string.IsNullOrWhiteSpace(boneName)) continue;
                    var bone = animator.GetUnityBone(boneName);
                    if (bone != null) positionRefTransforms.Add(bone);
                }
            }

            List<Transform> rotationRefTransforms = new List<Transform>();
            if (referenceRotationBones != null)
            {
                foreach (var boneName in referenceRotationBones)
                {
                    if (string.IsNullOrWhiteSpace(boneName)) continue;
                    var bone = animator.GetUnityBone(boneName);
                    if (bone != null) rotationRefTransforms.Add(bone);
                }
            }

            if (positionRefTransforms.Count == 0 && rotationRefTransforms.Count == 0) return;

            // Gather the union of keyframe times across all reference bones' transform curves - these are the only
            // moments at which the baked root motion needs new keyframes.
            HashSet<float> times = new HashSet<float>();
            void CollectTimesForBone(Transform bone)
            {
                if (!source.rawAnimation.TryGetTransformCurve(bone.name, out var curve) || curve == null) return;

                void Collect(EditableAnimationCurve c) { if (c != null) for (int a = 0; a < c.length; a++) times.Add(c[a].time); }
                Collect(curve.localPositionCurveX); Collect(curve.localPositionCurveY); Collect(curve.localPositionCurveZ);
                Collect(curve.localRotationCurveX); Collect(curve.localRotationCurveY); Collect(curve.localRotationCurveZ); Collect(curve.localRotationCurveW);
            }
            foreach (var bone in positionRefTransforms) CollectTimesForBone(bone);
            foreach (var bone in rotationRefTransforms) CollectTimesForBone(bone);

            if (times.Count == 0) times.Add(0f);

            var sortedTimes = new List<float>(times);
            sortedTimes.Sort();

            // Child bones directly parented to the root - their world pose is preserved (except on the masked axes)
            // by compensating their local curves inversely to whatever gets baked onto the root. Only actual
            // poseable/IK bones are included here - other transforms parented to the root bone (e.g. mesh/visual
            // objects used purely for display) must not get animation curves created for them.
            List<Transform> rootChildren = new List<Transform>();
            for (int a = 0; a < rootBone.childCount; a++)
            {
                var child = rootBone.GetChild(a);
                if (child == null) continue;
                if (!animator.avatar.IsPoseableBone(child.name, animator.FindBoneTransform) && !animator.avatar.IsIkBone(child.name)) continue;

                rootChildren.Add(child);
            } 

            // The children's own key times must be baked too. Any child key left at a time we don't rewrite would keep its old local
            // value, which is no longer correct relative to the root's new transform. (The root's own keys matter only when its curves are kept.)
            foreach (var child in rootChildren) CollectTimesForBone(child);
            if (additive) CollectTimesForBone(rootBone);
            sortedTimes = new List<float>(times);
            sortedTimes.Sort();

            // --- Read pass: evaluate every bone we need at every time BEFORE any curve is modified. Reading and
            // writing in the same pass would let already-baked keyframes leak into later Evaluate() samples (via
            // interpolation), causing drift/motion at times where the reference bones never actually moved.
            int timeCount = sortedTimes.Count;
            var originalRootPos = new Vector3[timeCount];
            var originalRootRot = new Quaternion[timeCount];
            var refPositions = new Vector3[timeCount];
            var refRotations = new Quaternion[timeCount];
            var originalChildPos = new Vector3[rootChildren.Count][];
            var originalChildRot = new Quaternion[rootChildren.Count][];
            for (int c = 0; c < rootChildren.Count; c++)
            {
                originalChildPos[c] = new Vector3[timeCount];
                originalChildRot[c] = new Quaternion[timeCount];
            }

            for (int t = 0; t < timeCount; t++)
            {
                float time = sortedTimes[t];

                ignoreRootCurves = !additive;
                (originalRootPos[t], originalRootRot[t]) = EvaluateWorldTransform(rootBone, time);
                ignoreRootCurves = false;

                Vector3 refPosition = Vector3.zero;
                if (positionRefTransforms.Count > 0)
                {
                    float weight = 1f / positionRefTransforms.Count;
                    foreach (var bone in positionRefTransforms)
                    {
                        var (pos, _) = EvaluateWorldTransform(bone, time);
                        refPosition += pos * weight;
                    }
                }
                refPositions[t] = refPosition;

                Quaternion refRotation = Quaternion.identity;
                if (rotationRefTransforms.Count > 0)
                {
                    float weight = 1f / rotationRefTransforms.Count;
                    foreach (var bone in rotationRefTransforms)
                    {
                        var (_, rot) = EvaluateWorldTransform(bone, time);
                        refRotation = Quaternion.Slerp(Quaternion.identity, rot, weight) * refRotation;
                    }
                }
                refRotations[t] = refRotation;

                for (int c = 0; c < rootChildren.Count; c++)
                {
                    (originalChildPos[c][t], originalChildRot[c][t]) = EvaluateWorldTransform(rootChildren[c], time);
                }
            }

            // The root must remain at its own default position/rotation at the first sampled frame - only the
            // reference's own delta motion (relative to this first frame) is ever applied on top of the root's
            // original transform. The root is never snapped to the reference's actual position/orientation.
            bool doRotation = rotationRefTransforms.Count > 0 &&
                positionMode != Swole.ModelEditor.RootMotionPositionMode.LeftRight &&
                positionMode != Swole.ModelEditor.RootMotionPositionMode.ForwardBack;

            var editRecord = BeginNewAnimationEditRecord();
            bool changed = false;

            AnimationUtils.GetOrCreateTransformCurve(out ITransformCurve rootCurveIface, rootBone.name, source.rawAnimation, restPose); 
            if (!(rootCurveIface is TransformCurve rootCurve))
            {
                CommitAnimationEditRecord();
                return;
            }

            editRecord.SetOriginalRawTransformCurveState(rootCurve);

            var childCurves = new List<TransformCurve>();
            foreach (var child in rootChildren)
            {
                AnimationUtils.GetOrCreateTransformCurve(out ITransformCurve childCurveIface, child.name, source.rawAnimation, restPose);
                if (childCurveIface is TransformCurve childCurve)
                {
                    editRecord.SetOriginalRawTransformCurveState(childCurve);
                    childCurves.Add(childCurve);
                }
                else
                {
                    childCurves.Add(null);
                }
            }

            if (!additive)
            {
                // Replace mode: discard the root bone's existing curves so the bake fully defines them.
                rootCurve.localPositionCurveX?.ClearKeys(); rootCurve.localPositionCurveY?.ClearKeys(); rootCurve.localPositionCurveZ?.ClearKeys();
                rootCurve.localRotationCurveX?.ClearKeys(); rootCurve.localRotationCurveY?.ClearKeys(); rootCurve.localRotationCurveZ?.ClearKeys(); rootCurve.localRotationCurveW?.ClearKeys();
            }

            // --- Write pass: compute and write the new root/child keyframes using only the cached original data.
            Quaternion prevRootLocalRot = Quaternion.identity;
            var prevChildLocalRot = new Quaternion[rootChildren.Count];

            // Heading (yaw direction) of the rotation reference at each time. Bones in these rigs run head to tail along local +Y, so a bone's
            // heading is found by tilting it upright (the minimal rotation taking its +Y onto the vertical axis) and flattening its +Z.
            // This stays accurate when the bone is lying down, where simply flattening +Z degenerates (e.g. lying on the back points +Z straight up).
            // Near upside down the upright tilt is ill-defined, so blend towards the flattened +Z there instead (which is horizontal in that pose).
            Vector3[] refHeadings = null;
            if (doRotation)
            {
                refHeadings = new Vector3[timeCount];
                Vector3 vertical = verticalAxis.normalized;
                Vector3 lastHeading = Vector3.zero;
                for (int t = 0; t < timeCount; t++)
                {
                    Quaternion r = refRotations[t];
                    Vector3 up = r * Vector3.up;
                    Vector3 fwd = r * Vector3.forward;
                    float upDot = Vector3.Dot(up, vertical);

                    Vector3 uprightHeading = upDot > -0.99f ? Vector3.ProjectOnPlane(Quaternion.FromToRotation(up, vertical) * fwd, vertical) : Vector3.zero;
                    Vector3 flatHeading = Vector3.ProjectOnPlane(fwd, vertical);

                    float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.85f, -0.4f, upDot)); // 1 = upright method, 0 = flattened forward
                    Vector3 heading = (uprightHeading.normalized * w) + (flatHeading.normalized * (1f - w));
                    if (heading.sqrMagnitude < 1e-6f) heading = lastHeading; // Degenerate this frame; hold the previous heading
                    heading = heading.normalized;

                    refHeadings[t] = heading;
                    if (heading.sqrMagnitude > 0f) lastHeading = heading;
                }
                // Fill any leading degenerate frames with the first valid heading
                Vector3 firstValid = Vector3.zero;
                foreach (var h in refHeadings) if (h.sqrMagnitude > 0f) { firstValid = h; break; }
                for (int t = 0; t < timeCount && refHeadings[t].sqrMagnitude <= 0f; t++) refHeadings[t] = firstValid;
            }

            for (int t = 0; t < timeCount; t++)
            {
                float time = sortedTimes[t];

                Vector3 trackedPosDelta = positionRefTransforms.Count > 0 ? MaskWorldDelta(refPositions[t] - refPositions[0]) : Vector3.zero;
                Vector3 newRootWorldPos = originalRootPos[t] + trackedPosDelta;

                Quaternion newRootWorldRot = originalRootRot[t];
                if (doRotation)
                {
                    float trackedYaw = Vector3.SignedAngle(refHeadings[0], refHeadings[t], verticalAxis); // Pure rotation about the vertical axis; stays well defined at 180 degrees, unlike FromToRotation which picks an arbitrary axis for opposing vectors
                    Quaternion trackedRotDelta = Quaternion.AngleAxis(trackedYaw, verticalAxis);
                    newRootWorldRot = trackedRotDelta * originalRootRot[t];
                }

                Vector3 newRootLocalPos = Quaternion.Inverse(rootParentWorldRotation) * (newRootWorldPos - rootBone.parent.position);
                Quaternion newRootLocalRot = Quaternion.Inverse(rootParentWorldRotation) * newRootWorldRot;
                if (t > 0 && Quaternion.Dot(prevRootLocalRot, newRootLocalRot) < 0f) newRootLocalRot = new Quaternion(-newRootLocalRot.x, -newRootLocalRot.y, -newRootLocalRot.z, -newRootLocalRot.w); // Keep keys in the same hemisphere so per-component curves interpolate along the short path
                prevRootLocalRot = newRootLocalRot;
                if (rootCurve.localPositionCurveX == null) rootCurve.localPositionCurveX = new EditableAnimationCurve();
                if (rootCurve.localPositionCurveY == null) rootCurve.localPositionCurveY = new EditableAnimationCurve();
                if (rootCurve.localPositionCurveZ == null) rootCurve.localPositionCurveZ = new EditableAnimationCurve();
                if (rootCurve.localRotationCurveX == null) rootCurve.localRotationCurveX = new EditableAnimationCurve();
                if (rootCurve.localRotationCurveY == null) rootCurve.localRotationCurveY = new EditableAnimationCurve();
                if (rootCurve.localRotationCurveZ == null) rootCurve.localRotationCurveZ = new EditableAnimationCurve();
                if (rootCurve.localRotationCurveW == null) rootCurve.localRotationCurveW = new EditableAnimationCurve();

                rootCurve.localPositionCurveX.AddOrReplaceKey(time, newRootLocalPos.x, true, true, newRootLocalPos.x, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                rootCurve.localPositionCurveY.AddOrReplaceKey(time, newRootLocalPos.y, true, true, newRootLocalPos.y, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                rootCurve.localPositionCurveZ.AddOrReplaceKey(time, newRootLocalPos.z, true, true, newRootLocalPos.z, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);

                rootCurve.localRotationCurveX.AddOrReplaceKey(time, newRootLocalRot.x, true, true, newRootLocalRot.x, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                rootCurve.localRotationCurveY.AddOrReplaceKey(time, newRootLocalRot.y, true, true, newRootLocalRot.y, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                rootCurve.localRotationCurveZ.AddOrReplaceKey(time, newRootLocalRot.z, true, true, newRootLocalRot.z, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                rootCurve.localRotationCurveW.AddOrReplaceKey(time, newRootLocalRot.w, true, true, newRootLocalRot.w, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);

                // Compensate each direct child of the root so its world pose is unaffected by the root's new transform,
                // except on the masked axes (where the child is meant to move along with the newly-baked root motion).
                for (int c = 0; c < rootChildren.Count; c++)
                {
                    var childCurve = childCurves[c];
                    if (childCurve == null) continue;

                    Vector3 childWorldPos = originalChildPos[c][t];
                    Quaternion childWorldRot = originalChildRot[c][t];

                    Vector3 newChildLocalPos = Quaternion.Inverse(newRootWorldRot) * (childWorldPos - newRootWorldPos);
                    Quaternion newChildLocalRot = Quaternion.Inverse(newRootWorldRot) * childWorldRot;
                    if (t > 0 && Quaternion.Dot(prevChildLocalRot[c], newChildLocalRot) < 0f) newChildLocalRot = new Quaternion(-newChildLocalRot.x, -newChildLocalRot.y, -newChildLocalRot.z, -newChildLocalRot.w);
                    prevChildLocalRot[c] = newChildLocalRot;

                    if (childCurve.localPositionCurveX == null) childCurve.localPositionCurveX = new EditableAnimationCurve();
                    if (childCurve.localPositionCurveY == null) childCurve.localPositionCurveY = new EditableAnimationCurve();
                    if (childCurve.localPositionCurveZ == null) childCurve.localPositionCurveZ = new EditableAnimationCurve();
                    if (childCurve.localRotationCurveX == null) childCurve.localRotationCurveX = new EditableAnimationCurve();
                    if (childCurve.localRotationCurveY == null) childCurve.localRotationCurveY = new EditableAnimationCurve();
                    if (childCurve.localRotationCurveZ == null) childCurve.localRotationCurveZ = new EditableAnimationCurve();
                    if (childCurve.localRotationCurveW == null) childCurve.localRotationCurveW = new EditableAnimationCurve();

                    childCurve.localPositionCurveX.AddOrReplaceKey(time, newChildLocalPos.x, true, true, newChildLocalPos.x, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                    childCurve.localPositionCurveY.AddOrReplaceKey(time, newChildLocalPos.y, true, true, newChildLocalPos.y, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                    childCurve.localPositionCurveZ.AddOrReplaceKey(time, newChildLocalPos.z, true, true, newChildLocalPos.z, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);

                    childCurve.localRotationCurveX.AddOrReplaceKey(time, newChildLocalRot.x, true, true, newChildLocalRot.x, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                    childCurve.localRotationCurveY.AddOrReplaceKey(time, newChildLocalRot.y, true, true, newChildLocalRot.y, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                    childCurve.localRotationCurveZ.AddOrReplaceKey(time, newChildLocalRot.z, true, true, newChildLocalRot.z, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                    childCurve.localRotationCurveW.AddOrReplaceKey(time, newChildLocalRot.w, true, true, newChildLocalRot.w, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew);
                }

                changed = true;
            }

            editRecord.RecordRawTransformCurveEdit(rootCurve);
            foreach (var childCurve in childCurves) if (childCurve != null) editRecord.RecordRawTransformCurveEdit(childCurve); 

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }

        #endregion

        #region IK Rekeying

        public void RekeyActiveIkTargets() => RekeyIk(true, true, false);
        public void RekeyActiveIkBendGoals() => RekeyIk(true, false, true);
        public void RekeyActiveIk() => RekeyIk(true, true, true);

        public void RekeyInactiveIkTargets() => RekeyIk(false, true, false);
        public void RekeyInactiveIkBendGoals() => RekeyIk(false, false, true);
        public void RekeyInactiveIk() => RekeyIk(false, true, true);

        public void RekeyIk(bool activeIk, bool includeTargets, bool includeBendGoals) => RekeyIk(ActiveAnimatable, CurrentSource, activeIk, includeTargets, includeBendGoals);
        /// <summary>
        /// For each existing keyframe of the matching ik bones, re-evaluates the key's value so it matches the ik bone's FK equivalent pose at that key's time.
        /// Only existing keys are modified (values only) - no keys or curves are created. Position and rotation are handled independently, so a bone with only rotation keys only has its rotation rekeyed.
        /// </summary>
        /// <param name="activeIk">If true, only ik bones whose ik group is toggled on in the editor are rekeyed; otherwise only those whose ik group is toggled off.</param>
        public void RekeyIk(ImportedAnimatable animatable, AnimationSource source, bool activeIk, bool includeTargets, bool includeBendGoals)
        {
            if (animatable == null || source == null || source.rawAnimation == null) return;
            var animator = animatable.animator;
            if (animator == null) return;

            var bones = animator.Bones;
            if (bones == null || bones.ikBones == null || bones.bones == null) return;

            Pause();

            var restPose = animatable.RestPose;
            var ikManager = animator.IkManager;
            Transform topTransform = animator.transform;
            Matrix4x4 topMatrix = topTransform.localToWorldMatrix;

            (Vector3 pos, Quaternion rot) SampleLocal(Transform t, float time)
            {
                Vector3 pos = t.localPosition;
                Quaternion rot = t.localRotation;
                var restFrame = AnimationUtils.GetPoseTransformFrame(t.name, restPose);
                if (restFrame != null)
                {
                    pos = restFrame.data.localPosition;
                    rot = restFrame.data.localRotation;
                }

                if (source.rawAnimation.TryGetTransformCurve(t.name, out var curve) && curve != null)
                {
                    if (curve.localPositionCurveX != null && curve.localPositionCurveX.length > 0) pos.x = curve.localPositionCurveX.Evaluate(time);
                    if (curve.localPositionCurveY != null && curve.localPositionCurveY.length > 0) pos.y = curve.localPositionCurveY.Evaluate(time);
                    if (curve.localPositionCurveZ != null && curve.localPositionCurveZ.length > 0) pos.z = curve.localPositionCurveZ.Evaluate(time);

                    if (curve.localRotationCurveX != null && curve.localRotationCurveX.length > 0) rot.x = curve.localRotationCurveX.Evaluate(time);
                    if (curve.localRotationCurveY != null && curve.localRotationCurveY.length > 0) rot.y = curve.localRotationCurveY.Evaluate(time);
                    if (curve.localRotationCurveZ != null && curve.localRotationCurveZ.length > 0) rot.z = curve.localRotationCurveZ.Evaluate(time);
                    if (curve.localRotationCurveW != null && curve.localRotationCurveW.length > 0) rot.w = curve.localRotationCurveW.Evaluate(time);
                }

                return (pos, rot.normalized);
            }

            // Local to world matrix of a transform at the given time, composed from the raw animation data (falling back to the rest pose) up to the animator's own transform.
            List<Transform> chain = new List<Transform>();
            Matrix4x4 EvaluateWorldMatrix(Transform t, float time)
            {
                chain.Clear();
                Transform current = t;
                bool reachedTop = false;
                while (current != null)
                {
                    if (current == topTransform)
                    {
                        reachedTop = true;
                        break;
                    }
                    chain.Add(current);
                    current = current.parent;
                }

                Matrix4x4 m = reachedTop ? topMatrix : Matrix4x4.identity;
                for (int a = chain.Count - 1; a >= 0; a--)
                {
                    var link = chain[a];
                    var (lp, lr) = SampleLocal(link, time);
                    m = m * Matrix4x4.TRS(lp, lr, link.localScale);
                }

                return m;
            }

            void CollectTimes(EditableAnimationCurve c, HashSet<float> times) { if (c != null) for (int a = 0; a < c.length; a++) times.Add(c[a].time); }

            var editRecord = BeginNewAnimationEditRecord();
            bool changed = false;

            for (int i = 0; i < bones.ikBones.Length; i++)
            {
                var ikBone = bones.ikBones[i];
                if (ikBone == null || ikBone.boneIndex < 0 || ikBone.fkBoneIndex < 0) continue;

                var avatarBone = ikBone.avatarBone;
                bool isTarget = avatarBone.type == CustomAvatar.IKBoneType.Target;
                bool isBendGoal = avatarBone.type == CustomAvatar.IKBoneType.BendGoal;
                if (!((isTarget && includeTargets) || (isBendGoal && includeBendGoals))) continue;

                var ikTransform = bones.bones[ikBone.boneIndex];
                var fkTransform = bones.bones[ikBone.fkBoneIndex];
                if (ikTransform == null || fkTransform == null) continue;

                var controller = ikBone.ikController;
                if (controller == null && ikManager != null && ikManager.TryFindAssociatedIKController(ikTransform, out var foundController)) controller = foundController;
                if (controller == null) continue;

                bool groupActive = animatable.TryGetIKGroup(controller.name, out var group) && group.active;
                if (groupActive != activeIk) continue;

                bool rekeyPosition = avatarBone.usePositionOffsetFK;
                bool rekeyRotation = avatarBone.useRotationOffsetFK;
                if (!rekeyPosition && !rekeyRotation) continue;

                if (!source.rawAnimation.TryGetTransformCurve(ikTransform.name, out var curve) || curve == null) continue;

                HashSet<float> posTimes = new HashSet<float>();
                HashSet<float> rotTimes = new HashSet<float>();
                if (rekeyPosition)
                {
                    CollectTimes(curve.localPositionCurveX, posTimes);
                    CollectTimes(curve.localPositionCurveY, posTimes);
                    CollectTimes(curve.localPositionCurveZ, posTimes);
                }
                if (rekeyRotation)
                {
                    CollectTimes(curve.localRotationCurveX, rotTimes);
                    CollectTimes(curve.localRotationCurveY, rotTimes);
                    CollectTimes(curve.localRotationCurveZ, rotTimes);
                    CollectTimes(curve.localRotationCurveW, rotTimes);
                }
                if (posTimes.Count == 0 && rotTimes.Count == 0) continue;

                Vector3 offsetPos = avatarBone.fkOffsetPosition;
                Quaternion offsetRot = Quaternion.Euler(avatarBone.fkOffsetEulerRotation);

                // Read pass: compute every new local value from the original data before anything is written.
                Dictionary<float, Vector3> newPositions = new Dictionary<float, Vector3>();
                Dictionary<float, Quaternion> newRotations = new Dictionary<float, Quaternion>();
                HashSet<float> allTimes = new HashSet<float>(posTimes);
                allTimes.UnionWith(rotTimes);
                foreach (var time in allTimes)
                {
                    Matrix4x4 fkWorld = EvaluateWorldMatrix(fkTransform, time);
                    Matrix4x4 parentWorld = ikTransform.parent == null ? Matrix4x4.identity : EvaluateWorldMatrix(ikTransform.parent, time);

                    if (posTimes.Contains(time))
                    {
                        Vector3 worldPos = fkWorld.MultiplyPoint3x4(offsetPos);
                        newPositions[time] = parentWorld.inverse.MultiplyPoint3x4(worldPos);
                    }
                    if (rotTimes.Contains(time))
                    {
                        Quaternion worldRot = fkWorld.rotation * offsetRot;
                        Quaternion localRot = Quaternion.Inverse(parentWorld.rotation) * worldRot;
                        var (_, originalRot) = SampleLocal(ikTransform, time);
                        if (Quaternion.Dot(originalRot, localRot) < 0f) localRot = new Quaternion(-localRot.x, -localRot.y, -localRot.z, -localRot.w); // Stay in the same hemisphere as the existing data so per-component interpolation is unaffected
                        newRotations[time] = localRot;
                    }
                }

                editRecord.SetOriginalRawTransformCurveState(curve);

                void RekeyComponent(EditableAnimationCurve c, Func<float, (bool, float)> getValue)
                {
                    if (c == null) return;
                    for (int k = 0; k < c.length; k++)
                    {
                        var key = c[k];
                        var (valid, value) = getValue(key.time);
                        if (!valid) continue;

                        key.value = value;
                        c.SetKey(k, key);
                        changed = true;
                    }
                }

                if (rekeyPosition)
                {
                    RekeyComponent(curve.localPositionCurveX, t => newPositions.TryGetValue(t, out var p) ? (true, p.x) : (false, 0f));
                    RekeyComponent(curve.localPositionCurveY, t => newPositions.TryGetValue(t, out var p) ? (true, p.y) : (false, 0f));
                    RekeyComponent(curve.localPositionCurveZ, t => newPositions.TryGetValue(t, out var p) ? (true, p.z) : (false, 0f));
                }
                if (rekeyRotation)
                {
                    RekeyComponent(curve.localRotationCurveX, t => newRotations.TryGetValue(t, out var r) ? (true, r.x) : (false, 0f));
                    RekeyComponent(curve.localRotationCurveY, t => newRotations.TryGetValue(t, out var r) ? (true, r.y) : (false, 0f));
                    RekeyComponent(curve.localRotationCurveZ, t => newRotations.TryGetValue(t, out var r) ? (true, r.z) : (false, 0f));
                    RekeyComponent(curve.localRotationCurveW, t => newRotations.TryGetValue(t, out var r) ? (true, r.w) : (false, 0f));
                }

                editRecord.RecordRawTransformCurveEdit(curve);
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }

        #endregion

        public GameObject promptMessageYesNo;
        public GameObject promptMessageYesNoCancel;
        public RectTransform confirmationMessageWindow; 

        protected const string _messageTag = "Message";
        protected const string _confirmTag = "Confirm";
        protected const string _cancelTag = "Cancel";
        protected const string _closeTag = "Close";
        private const string _actionNameTag = "ActionName";
        private const string _yesTag = "Yes";
        private const string _noTag = "No";

        public bool ShowPopupYesNo(string actionName, string message, VoidParameterlessDelegate onYes, VoidParameterlessDelegate onNo) => ShowPopupYesNo(promptMessageYesNo, actionName, message, onYes, onNo);
        public static bool ShowPopupYesNo(GameObject promptMessageYesNo, string actionName, string message, VoidParameterlessDelegate onYes, VoidParameterlessDelegate onNo)
        {
            if (promptMessageYesNo.gameObject.activeSelf) return false;

            CustomEditorUtils.SetComponentTextByName(promptMessageYesNo, _actionNameTag, actionName);
            CustomEditorUtils.SetComponentTextByName(promptMessageYesNo, _messageTag, message);
            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNo, _yesTag, () => { promptMessageYesNo.gameObject.SetActive(false); onYes?.Invoke(); });
            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNo, _noTag, () => { promptMessageYesNo.gameObject.SetActive(false); onNo?.Invoke(); });

            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNo, _closeTag, () => { promptMessageYesNo.gameObject.SetActive(false); onNo?.Invoke(); });

            promptMessageYesNo.gameObject.SetActive(true);
            promptMessageYesNo.transform.SetAsLastSibling();

            return true;
        }
        public bool ShowPopupYesNoCancel(string actionName, string message, VoidParameterlessDelegate onYes, VoidParameterlessDelegate onNo, VoidParameterlessDelegate onCancel) => ShowPopupYesNoCancel(promptMessageYesNoCancel, actionName, message, onYes, onNo, onCancel);
        public static bool ShowPopupYesNoCancel(GameObject promptMessageYesNoCancel, string actionName, string message, VoidParameterlessDelegate onYes, VoidParameterlessDelegate onNo, VoidParameterlessDelegate onCancel)
        {
            if (promptMessageYesNoCancel.gameObject.activeSelf) return false;

            CustomEditorUtils.SetComponentTextByName(promptMessageYesNoCancel, _actionNameTag, actionName);
            CustomEditorUtils.SetComponentTextByName(promptMessageYesNoCancel, _messageTag, message);
            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNoCancel, _yesTag, () => { promptMessageYesNoCancel.gameObject.SetActive(false); onYes?.Invoke(); });
            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNoCancel, _noTag, () => { promptMessageYesNoCancel.gameObject.SetActive(false); onNo?.Invoke(); });
            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNoCancel, _cancelTag, () => { promptMessageYesNoCancel.gameObject.SetActive(false); onCancel?.Invoke(); });

            CustomEditorUtils.SetButtonOnClickActionByName(promptMessageYesNoCancel, _closeTag, () => { promptMessageYesNoCancel.gameObject.SetActive(false); onCancel?.Invoke(); });

            promptMessageYesNoCancel.gameObject.SetActive(true);
            promptMessageYesNoCancel.transform.SetAsLastSibling();

            return true;
        }
        public void ShowPopupConfirmation(string message, VoidParameterlessDelegate onConfirm, VoidParameterlessDelegate onCancel = null) => ShowPopupConfirmation(confirmationMessageWindow, message, onConfirm, onCancel);
        public static void ShowPopupConfirmation(RectTransform confirmationMessageWindow, string message, VoidParameterlessDelegate onConfirm, VoidParameterlessDelegate onCancel = null)
        {
            if (confirmationMessageWindow == null) return;

            void Confirm()
            {
                confirmationMessageWindow.gameObject.SetActive(false);
                onConfirm?.Invoke();
            }

            confirmationMessageWindow.gameObject.SetActive(true);

            CustomEditorUtils.SetComponentTextByName(confirmationMessageWindow, _messageTag, message);

            CustomEditorUtils.SetButtonOnClickActionByName(confirmationMessageWindow, _confirmTag, Confirm);
            CustomEditorUtils.SetButtonOnClickActionByName(confirmationMessageWindow, _cancelTag, () => onCancel?.Invoke());
            CustomEditorUtils.SetButtonOnClickActionByName(confirmationMessageWindow, _closeTag, () => onCancel?.Invoke(), false, true, false); 
        }

        #region Package Linking

        public RectTransform packageLinkWindow;
        public Color colorUnbound = Color.red;
        public Color colorNotSynced = Color.yellow;
        public Color colorOutdated = Color.cyan;
        public Color colorSynced = Color.green;

        protected const string _sourceNameTag = "Name";
        protected const string _linkIconTag = "LinkIcon";
        protected const string _infoTag = "Info";
        protected const string _bindButtonTag = "BindButton";
        protected const string _pushButtonTag = "PushButton";
        protected const string _pullButtonTag = "PullButton";

        protected const string _unboundText = "UNBOUND";
        protected const string _localIsNewerText = "UNSYNCED CHANGES";
        protected const string _externalIsNewerText = "LINKED ASSET IS NEWER";
        protected const string _syncedText = "UP TO DATE";
        public void EvaluateAnimationAssetLink(AnimationSource target, CustomAnimation linkedAnim, VoidParameterlessDelegate onSynced, VoidParameterlessDelegate onLocalNewer, VoidParameterlessDelegate onLinkedNewer)
        {
            if (target.rawAnimation == null)
            {
                onLinkedNewer?.Invoke(); 
            }
            else
            {
                int dateComparison = linkedAnim.LastEditDate().CompareTo(target.rawAnimation.LastEditDate());
                if (target.IsDirty)
                {
                    if (dateComparison < 0)
                    {
                        onLocalNewer?.Invoke();
                    }
                    else if (dateComparison > 0)
                    {
                        onLinkedNewer?.Invoke();
                    }
                    else
                    {
                        onLocalNewer?.Invoke();
                    }
                }
                else
                {
                    if (dateComparison > 0)
                    {
                        onLinkedNewer?.Invoke();
                    }
                    else
                    {
                        onSynced?.Invoke();
                    }
                }
            }
        }

        protected VoidParameterlessDelegate syncPackageLinkWindow;
        public void SyncPackageLinkWindow()
        {
            if (syncPackageLinkWindow != null)
            {
                if (packageLinkWindow == null || !packageLinkWindow.gameObject.activeInHierarchy)
                {
                    syncPackageLinkWindow = null;
                } 
                else
                {
                    syncPackageLinkWindow();
                }
            }
        }
        public void RefreshPackageLinksUI()
        {
            SyncPackageLinkWindow();
            RefreshAnimatableListUI(); 
        }
        public void OpenPackageLinkWindow(AnimationSource target)
        {
            if (target == null || packageLinkWindow == null) return; 

            packageLinkWindow.gameObject.SetActive(true);
            packageLinkWindow.SetAsLastSibling();
            CustomEditorUtils.SetInputFieldOnValueChangeAction(packageLinkWindow, null);

            var rT_name = packageLinkWindow.FindDeepChildLiberal(_sourceNameTag);
            var rT_icon = packageLinkWindow.FindDeepChildLiberal(_linkIconTag);

            var rT_info = packageLinkWindow.FindDeepChildLiberal(_infoTag);

            var rT_bindButton = packageLinkWindow.FindDeepChildLiberal(_bindButtonTag);
            var rT_pushButton = packageLinkWindow.FindDeepChildLiberal(_pushButtonTag);
            var rT_pullButton = packageLinkWindow.FindDeepChildLiberal(_pullButtonTag);

            var errorMessage = packageLinkWindow.GetComponentInChildren<UIPopupMessageFadable>(true);
            void ShowError(string message)
            {
                if (errorMessage == null) return;
                errorMessage.SetMessage(message).SetDisplayTime(errorMessage.DefaultDisplayTime).Show(); 
            }

            exportTarget = target;

            VarRef<bool> tempFlag = new VarRef<bool>(true);
            void SetPushPullMode(ContentManager.LocalPackage localPackage)
            {
                tempFlag.value = true;
                CustomEditorUtils.SetInputFieldText(packageLinkWindow, localPackage.GetIdentityString());
                CustomEditorUtils.SetInputFieldOnValueChangeAction(packageLinkWindow, (string value) =>
                {
                    if (ContentManager.TryFindLocalPackage(value, out ContentManager.LocalPackage localPackage) && localPackage.GetIdentity().Equals(target.package))
                    {
                        if (!tempFlag) 
                        {
                            target.package = localPackage.GetIdentity(); 
                            SetPushPullMode(localPackage); 
                        }
                    } 
                    else if (tempFlag)
                    {
                        tempFlag.value = false;
                        SetBindMode();
                    }
                });

                void IsSynced()
                {
                    if (rT_info != null) CustomEditorUtils.SetComponentTextAndColor(rT_info, _syncedText, colorSynced);
                    if (rT_name != null) CustomEditorUtils.SetComponentTextAndColor(rT_name, target.DisplayName, colorSynced);
                    if (rT_icon != null)
                    {
                        var img = rT_icon.GetComponentInChildren<Image>();
                        if (img != null) img.color = colorSynced;
                    }
                }
                void IsNotSynced()
                {
                    if (rT_info != null) CustomEditorUtils.SetComponentTextAndColor(rT_info, _localIsNewerText, colorNotSynced);
                    if (rT_name != null) CustomEditorUtils.SetComponentTextAndColor(rT_name, target.DisplayName, colorNotSynced);
                    if (rT_icon != null)
                    {
                        var img = rT_icon.GetComponentInChildren<Image>();
                        if (img != null) img.color = colorNotSynced;
                    }
                }
                void IsOutdated()
                {
                    if (rT_info != null) CustomEditorUtils.SetComponentTextAndColor(rT_info, _externalIsNewerText, colorOutdated);
                    if (rT_name != null) CustomEditorUtils.SetComponentTextAndColor(rT_name, target.DisplayName, colorOutdated);
                    if (rT_icon != null)
                    {
                        var img = rT_icon.GetComponentInChildren<Image>();
                        if (img != null) img.color = colorOutdated;
                    }
                }
                void CheckSync()
                {
                    if (target == null || !target.IsValid)
                    {
                        if (packageLinkWindow != null) packageLinkWindow.gameObject.SetActive(false);
                        return;
                    }

                    if (!ContentManager.TryFindLocalPackage(target.package, out ContentManager.LocalPackage localPackage)) // Checks for null
                    {
                        CustomEditorUtils.SetInputFieldText(packageLinkWindow, string.Empty); 
                        SetBindMode(); 
                        return; 
                    }

                    if (localPackage.Content.TryFind<CustomAnimation>(out var linkedAnim, target.syncedName))
                    {
                        EvaluateAnimationAssetLink(target, linkedAnim, IsSynced, IsNotSynced, IsOutdated);
                        if (rT_pullButton != null) CustomEditorUtils.SetButtonInteractable(rT_pullButton, true);
                    }
                    else
                    {
                        IsNotSynced();
                        if (rT_pullButton != null) CustomEditorUtils.SetButtonInteractable(rT_pullButton, false);
                    }
                }
                syncPackageLinkWindow = CheckSync;
                CheckSync();

                if (rT_bindButton != null) rT_bindButton.gameObject.SetActive(false);
                if (rT_pushButton != null) 
                {
                    rT_pushButton.gameObject.SetActive(true);
                    CustomEditorUtils.SetButtonOnClickAction(rT_pushButton, () =>
                    {
                        PushTargetToPackage(target);
                    });
                }
                if (rT_pullButton != null) 
                {
                    rT_pullButton.gameObject.SetActive(true);
                    CustomEditorUtils.SetButtonOnClickAction(rT_pullButton, () =>
                    {
                        void DoIt()
                        {
                            if (PullTargetFromPackage(target))
                            {
                                IsSynced();
                                RefreshTimeline();
                            }
                        }
                        if (target.IsDirty)
                        {
                            ShowPopupConfirmation($"This pull will overwrite your current changes to '{target.DisplayName}' � are you sure?", DoIt);
                        }
                        else 
                        { 
                            DoIt(); 
                        }
                    });
                    CustomEditorUtils.SetButtonInteractable(rT_pullButton, localPackage.Content.Contains(target.syncedName, typeof(CustomAnimation)));
                }
            }
            void SetBindMode()
            {
                if (rT_info != null) CustomEditorUtils.SetComponentTextAndColor(rT_info, _unboundText, colorUnbound);
                if (rT_name != null) CustomEditorUtils.SetComponentTextAndColor(rT_name, target.DisplayName, colorUnbound);
                if (rT_icon != null)
                {
                    var img = rT_icon.GetComponentInChildren<Image>();
                    if (img != null) img.color = colorUnbound;
                }

                if (rT_bindButton != null)
                {
                    rT_bindButton.gameObject.SetActive(true);
                    CustomEditorUtils.SetButtonOnClickAction(rT_bindButton, () =>
                    {
                        string targetPackageID = CustomEditorUtils.GetInputFieldText(packageLinkWindow);
                        var temp = new PackageIdentifier(targetPackageID);
                        var result = BindTargetToPackage(target, new PackageIdentifier(targetPackageID), out ContentManager.LocalPackage package);
                        RefreshAnimatableListUI(); 
                        if (result)
                        {
                            SetPushPullMode(package);
                        } 
                        else
                        {
                            ShowError($"Failed to bind to package '{targetPackageID}'");        
                        }
                    });
                }

                if (rT_pushButton != null) rT_pushButton.gameObject.SetActive(false);
                if (rT_pullButton != null) rT_pullButton.gameObject.SetActive(false);
            }

            if (ContentManager.TryFindLocalPackage(target.package, out ContentManager.LocalPackage localPackage))
            {
                SetPushPullMode(localPackage); 
            } 
            else
            {
                CustomEditorUtils.SetInputFieldText(packageLinkWindow, string.Empty);
                SetBindMode(); 
            }
        }

        public void CreateNewProject(GameObject newProjectWindow)
        {

        }

        protected AnimationSource exportTarget;
        protected PackageIdentifier packageTarget;

        public void BindTargetToPackage() => BindTargetToPackage(exportTarget, packageTarget);
        public bool BindTargetToPackage(AnimationSource exportTarget, PackageIdentifier packageTarget) => BindTargetToPackage(exportTarget, packageTarget, out _);
        public bool BindTargetToPackage(AnimationSource exportTarget, PackageIdentifier packageTarget, out ContentManager.LocalPackage localPackage) 
        {
            localPackage = default;          
            if (exportTarget == null) return false;

            this.exportTarget = exportTarget;
            this.packageTarget = packageTarget;

            return exportTarget.BindToPackage(packageTarget, out localPackage);
        }

        public void PushTargetToPackage() => PushTargetToPackage(exportTarget);
        public bool PushTargetToPackage(AnimationSource target)
        {
            try
            {
                this.exportTarget = target;
                if (target.PushToPackage())
                {
                    RefreshPackageLinksUI(); 
                    return true;
                }
            }
            catch (Exception ex)
            {
                swole.LogError($"Encountered exception while attempting to push content to package '{target.package}'");
                swole.LogError(ex);
            }

            return false;
        }
        public void PullTargetFromPackage() => PullTargetFromPackage(exportTarget);
        public bool PullTargetFromPackage(AnimationSource target)
        {
            try
            {
                this.exportTarget = target;
                if (target.PullFromPackage())
                {
                    RefreshPackageLinksUI();
                    return true;
                }
            }
            catch (Exception ex)
            {
                swole.LogError($"Encountered exception while attempting to pull content from package '{target.package}'");
                swole.LogError(ex);
            }

            return false;
        }

        #endregion

        #region Save/Load Session Window

        public static string AnimationEditorSessionDirectoryPath => Path.Combine(swole.AssetDirectory.FullName, ContentManager.folderNames_Editors, ContentManager.folderNames_AnimationEditor, ContentManager.folderNames_Sessions);

        protected const string _saveTag = "Save";

        public RectTransform saveSessionWindow;
        public static bool CheckIfSessionFileExists(string sessionName)
        {
            string path = AnimationEditorSessionDirectoryPath;
            if (Directory.Exists(path))
            {
                if (File.Exists(Path.Combine(path, $"{sessionName}.{ContentManager.fileExtension_Generic}"))) return true;  
            }
            return false;
        }
        public static bool SaveSessionInDefaultDirectory(Session session)
        {
            if (session == null) return false;

            try
            {
                var dir = Directory.CreateDirectory(AnimationEditorSessionDirectoryPath);
                if (SaveSession(dir, session, swole.DefaultLogger))
                {
                    session.IsDirty = false;
                    return true;
                }
            } 
            catch(Exception ex)
            {
                swole.LogError($"Encountered exception while trying to save session '{session.name}' to default directory");
                swole.LogError(ex);
            }
            return false;
        }
        public void SaveCurrentSessionInDefaultDirectory() 
        {
            SaveSessionInDefaultDirectory(currentSession);
            SyncSaveButton(currentSession);
        }
        public void OpenSessionSaveWindow() => OpenSessionSaveWindow(saveSessionWindow);
        public void OpenSessionSaveWindow(RectTransform window)
        {
            if (window == null) return;

            window.gameObject.SetActive(true);
            window.SetAsLastSibling();

            SyncSessionSaveWindow(window);

            CustomEditorUtils.SetButtonOnClickActionByName(window, _saveTag, () =>
            {
                var session = currentSession;
                if (session != null)
                {
                    string sessionName = CustomEditorUtils.GetInputFieldText(window);
                    if (string.IsNullOrWhiteSpace(sessionName)) sessionName = session.name;  

                    void Save()
                    {
                        session.name = sessionName;
                        SaveSessionInDefaultDirectory(session);
                        SyncSessionSaveWindow();
                        SyncSaveButton(session);
                    }

                    if (session.name != sessionName && CheckIfSessionFileExists(sessionName))
                    {
                        ShowPopupConfirmation($"A session with the name '{sessionName}' already exists. Are you sure you want to overwrite it?", Save);
                    }
                    else Save();
                }
            });
        }
        protected void SyncSessionSaveWindow() => SyncSessionSaveWindow(saveSessionWindow);
        protected void SyncSessionSaveWindow(RectTransform window)
        {
            CustomEditorUtils.SetInputFieldText(window, currentSession == null ? "null session" : currentSession.name);
            CustomEditorUtils.SetComponentTextAndColorByName(window, _infoTag, currentSession == null ? "NULL" : (currentSession.IsDirty ? "UNSAVED CHANGES" : "SAVED"), currentSession == null ? colorUnbound : (currentSession.IsDirty ? colorNotSynced : colorSynced));

            CustomEditorUtils.SetButtonInteractableByName(window, _saveTag, currentSession != null); 
        }
        public void QuickSaveCurrentSession()
        {
            var currentSession = CurrentSession;

            if (string.IsNullOrWhiteSpace(currentSession.name) || !CheckIfSessionFileExists(currentSession.name))
            {
                OpenSessionSaveWindow();
                return;
            }

            SaveSessionInDefaultDirectory(currentSession);
            SyncSaveButton(currentSession);
        }
        public RectTransform saveButton;
        public void SyncSaveButton() => SyncSaveButton(CurrentSession);
        public void SyncSaveButton(Session session)
        {
            if (saveButton == null) return;

            bool savedBefore = !(session == null || string.IsNullOrWhiteSpace(session.name) || !CheckIfSessionFileExists(session.name));
            if (session != null && !savedBefore) session.IsDirty = true; // set raw to avoid calling other methods 

            var notSaved = saveButton.FindDeepChildLiberal("NotSaved");
            if (notSaved != null) notSaved.gameObject.SetActive(!savedBefore); 

            var unSaved = saveButton.FindDeepChildLiberal("Unsaved");
            if (unSaved != null) unSaved.gameObject.SetActive(savedBefore && (session == null || session.IsDirty));

            var saved = saveButton.FindDeepChildLiberal("Saved");
            if (saved != null) saved.gameObject.SetActive(savedBefore && !(session == null || session.IsDirty)); 
        }

        public RectTransform loadSessionWindow;
        public void OpenSessionLoadWindow() => OpenSessionLoadWindow(loadSessionWindow);
        protected static readonly List<FileInfo> _tempFiles = new List<FileInfo>(); 
        public void OpenSessionLoadWindow(RectTransform window)
        {
            if (window == null) return;

            window.gameObject.SetActive(true);
            window.SetAsLastSibling();

            try
            {
                var list = window.GetComponentInChildren<UIRecyclingList>();
                if (list == null) return;

                list.Clear();

                var dir = Directory.CreateDirectory(AnimationEditorSessionDirectoryPath);
                if (dir != null)
                {
                    var files = dir.GetFiles($"*.{ContentManager.fileExtension_Generic}", SearchOption.TopDirectoryOnly);
                    _tempFiles.Clear();
                    _tempFiles.AddRange(files);
                    _tempFiles.Sort((FileInfo x, FileInfo y) => y.LastWriteTime.CompareTo(x.LastWriteTime)); 
                     
                    foreach(var file in _tempFiles)
                    {
                        var temp = list.AddNewMember(Path.GetFileNameWithoutExtension(file.FullName), () =>
                        {
                            void Load()
                            {
                                var session = LoadSessionFromFile(file, swole.DefaultLogger);
                                if (session != null) 
                                { 
                                    LoadSession(session);
                                    window.gameObject.SetActive(false);
                                } 
                                else
                                {
                                    var errorMsg = window.GetComponentInChildren<UIPopupMessageFadable>();
                                    if (errorMsg != null) errorMsg.SetMessage("Failed to load session.").SetDisplayTime(errorMsg.DefaultDisplayTime).Show();
                                }
                            }

                            if (currentSession != null && currentSession.IsDirty)
                            {
                                ShowPopupConfirmation("Current session has unsaved changes that will be lost. Are you sure?", Load);
                            }
                            else Load();
                        }, false, null, file.FullName);
                    }
                    _tempFiles.Clear();
                }

                list.Refresh();
                for(int a = 0; a < list.VisibleMemberInstanceCount; a++)
                {
                    var inst = list.GetVisibleMemberInstance(a);
                    if (inst == null || inst.gameObject == null) continue;

                    CustomEditorUtils.SetButtonOnClickActionByName(inst.gameObject, "Delete", () =>
                    {
                        var visIndex = list.IndexOfVisibleMemberInstance(inst);
                        if (visIndex < 0) return;

                        var memIndex = list.GetMemberIndexFromVisibleIndex(visIndex);
                        if (memIndex < 0) return;

                        var mem = list.GetMember(memIndex);
                        if (mem.storage is string path)
                        {
                            void Delete()
                            {
                                if (File.Exists(path))
                                {
                                    File.Delete(path);
                                }

                                list.RemoveMember(mem);
                                list.Refresh();

                                SyncSaveButton();
                            }

                            ShowPopupConfirmation($"Are you sure you want to delete the session '{mem.name}'? This cannot be undone!", Delete); 
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                swole.LogError($"Encountered exception while trying to open load session window");
                swole.LogError(ex);
            }
        }

        #endregion

        #region Animation Events

        protected const string str_name = "name";
        protected const string str_frame = "frame";
        protected const string str_edit = "edit";
        protected const string str_up = "up";
        protected const string str_down = "down";
        protected const string str_delete = "delete";
        protected const string str_addEvent = "addEvent";
        protected const string str_addEventToFrame = "addEventToFrame";
        private static string GetFrameHeader(int frameIndex) => $"{str_frame} {frameIndex}".ToUpper();
        public RectTransform animationEventsWindow;
        private static int FrameListSort(UIRecyclingList.MemberData memA, UIRecyclingList.MemberData memB)
        {
            int frameA = -1;
            int frameB = -1;
            if (memA.storage is int) frameA = (int)memA.storage;
            if (memB.storage is int) frameB = (int)memB.storage; 

            return (int)Mathf.Sign(frameA - frameB);
        }
        protected void RefreshAnimationEventKeyframes()
        {
            if (editMode != EditMode.ANIMATION_EVENTS) return; 
            RefreshKeyframes();
        }
        public void OpenAnimationEventsWindow() => OpenAnimationEventsWindow(animationEventsWindow);
        public void OpenAnimationEventsWindow(RectTransform window)
        {
            if (window == null) return;
            window.gameObject.SetActive(true);
            window.SetAsLastSibling(); 

            RefreshAnimationEventsWindow(window, ActiveAnimatable, CurrentSource);
        }

        public RectTransform animationEventEditWindow;
        public void OpenAnimationEventEditWindow(ImportedAnimatable animatable, AnimationSource source, CustomAnimation.Event _event, UIRecyclingList list = null, UIRecyclingList.MemberData listMember = default, UIRecyclingList parentList = null) => OpenAnimationEventEditWindow(animationEventEditWindow, animatable, source, _event, list, listMember, parentList);
        public void OpenAnimationEventEditWindow(RectTransform window, ImportedAnimatable animatable, AnimationSource source, CustomAnimation.Event _event, UIRecyclingList list = null, UIRecyclingList.MemberData listMember = default, UIRecyclingList parentList = null)
        {
            if (window == null) return;
            window.gameObject.SetActive(true);
            window.SetAsLastSibling();

            RefreshAnimationEventEditWindow(window, animatable, source, _event, list, listMember, parentList);
        }

        public void RefreshAnimationEventsWindow()
        {
            if (animationEventsWindow == null || !animationEventsWindow.gameObject.activeInHierarchy) return;
            RefreshAnimationEventsWindow(animationEventsWindow, ActiveAnimatable, CurrentSource); 
             
            if (animationEventEditWindow != null && animationEventEditWindow.gameObject.activeInHierarchy)
            {
                RefreshAnimationEventEditWindow(eventEditWindow_animatable, eventEditWindow_source, eventEditWindow_event, eventEditWindow_list, eventEditWindow_listMember, eventEditWindow_parentList);
            }
        }
        private readonly List<CustomAnimation.Event> _orderedEvents = new List<CustomAnimation.Event>();
        private static readonly List<CustomAnimation.Event> _tempEvents = new List<CustomAnimation.Event>();
        private static UIRecyclingList.MemberData GetFrameEventList(UIRecyclingList list, int frameIndex, out bool isNew)
        {
            isNew = false;

            string frameHeader = GetFrameHeader(frameIndex);
            var mem = list.FindMember(frameHeader);
            if (mem.id == null)
            {
                mem.name = frameHeader;
                mem.storage = frameIndex;
                mem.id = list.AddOrUpdateMember(mem, false);
                list.Sort(FrameListSort);
                isNew = true;
            }

            return mem;
        }
        public void RefreshAnimationEventsWindow(RectTransform window, ImportedAnimatable animatable, AnimationSource source)
        {
            if (window == null || !window.gameObject.activeInHierarchy) return;  
            var mainList = window.gameObject.GetComponentInChildren<UIRecyclingList>(); 
            if (mainList == null) return;
            mainList.autoRefreshChildLists = false;
            mainList.membersAreNotButtons = true; 

            CustomAnimation.Event[] eventArray = source == null ? null : source.GetOrCreateRawData().events; // for checking if events have been altered
            CustomAnimation.Event NewEventAtIndex(int frameIndex)
            {
                var anim = source.GetOrCreateRawData();

                var editRecord = BeginNewAnimationEditRecord(animatable, source);
                editRecord?.SetOriginalEvents(anim.events);

                var _events = new CustomAnimation.Event[anim.events == null ? 1 : anim.events.Length + 1];
                if (anim.events != null) anim.events.CopyTo(_events, 0);
                var _event = new CustomAnimation.Event("new_event_name", (float)AnimationTimeline.FrameToTimelinePosition(frameIndex, source.rawAnimation.framesPerSecond), 0, null);
                _event.Priority = 999999; // Forces the event to the end of the frame event list it gets added to (value will get replaced after by its index in the list)
                _events[_events.Length - 1] = _event; 
                anim.events = _events;

                source.MarkAsDirty();

                RefreshAnimationEventKeyframes();

                editRecord?.SetEditedEvents(anim.events);
                CommitAnimationEditRecord(editRecord);

                return _event; 
            }

            int prevStartIndex = -3;
            int prevEndIndex = -3;
            bool validRefresh = false;
            void Refreshed()
            {
                if ((mainList.VisibleRangeStart == prevStartIndex && mainList.VisibleRangeEnd == prevEndIndex) && !mainList.IsDirty && (source == null || source.rawAnimation == null || ReferenceEquals(eventArray, source.rawAnimation.events))) return;

                validRefresh = true;
                prevStartIndex = mainList.VisibleRangeStart;
                prevEndIndex = mainList.VisibleRangeEnd; 

                mainList.Clear();
                if (source != null && source.rawAnimation != null && source.rawAnimation.events != null)
                {
                    _orderedEvents.Clear();
                    eventArray = source.rawAnimation.events; 
                    _orderedEvents.AddRange(eventArray);
                    _orderedEvents.Sort(CustomAnimation.SortEventsAscending);   
                    foreach (var _event in _orderedEvents)
                    {
                        var frameEventListData = GetFrameEventList(mainList, AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)_event.TimelinePosition, source.rawAnimation.framesPerSecond), out bool isNewList);

                        if (isNewList)
                        {
                            void OnRefreshEventList(UIRecyclingList.MemberData data, GameObject inst) // Called by the parent list per member when the parent list is refreshed
                            {
                                if (!validRefresh) return;
                                if (data.storage is not int frameIndex) 
                                {
                                    swole.LogError($"[{nameof(AnimationEditor)}] Something went wrong with frameIndex storage"); 
                                    return; 
                                }

                                var frameEventList = inst.GetComponentInChildren<UIRecyclingList>(true);
                                if (frameEventList == null) return;

                                frameEventList.Clear();

                                void OnRefreshEvent(UIRecyclingList.MemberData data, GameObject inst) // Called by the frame list per member when that frame list is refreshed
                                {
                                    if (source.rawAnimation == null || data.storage is not CustomAnimation.Event _event) return;

                                    void RefreshEventName(string name)
                                    {
                                        _event.Name = data.name = name;
                                        data.id = frameEventList.AddOrUpdateMemberWithStorageComparison(data, false);

                                        source?.MarkAsDirty();
                                    }

                                    CustomEditorUtils.SetInputFieldTextByName(inst, str_name, _event.Name);
                                    CustomEditorUtils.SetInputFieldOnValueChangeActionByName(inst, str_name, RefreshEventName);

                                    void StartEditing() => OpenAnimationEventEditWindow(animationEventEditWindow, animatable, source, _event, frameEventList, data, mainList);
                                    CustomEditorUtils.SetButtonOnClickActionByName(inst, str_edit, StartEditing);

                                    void MoveUp()
                                    {
                                        int pos = data.id.index;
                                        int swapPos = pos + 1;

                                        var swapData = frameEventList.GetMember(swapPos);
                                        if (swapData.id != null)
                                        {
                                            data.id.index = swapPos;
                                            data.id = frameEventList.AddOrUpdateMemberWithStorageComparison(data, false);
                                            data.id.index = swapPos; // do it again incase id reference changed
                                            data.id = frameEventList.AddOrUpdateMemberWithStorageComparison(data, false);

                                            swapData.id.index = pos;
                                            frameEventList.AddOrUpdateMember(swapData, true);

                                            var editRecord = BeginNewAnimationEditRecord(animatable, source);
                                            editRecord?.SetOriginalEventState(_event);
                                            _event.Priority = swapPos;
                                            editRecord?.RecordEventStateEdit(_event);
                                            CommitAnimationEditRecord(editRecord);
                                        }

                                        source?.MarkAsDirty();
                                    }
                                    void MoveDown()
                                    {
                                        int pos = data.id.index;
                                        int swapPos = pos - 1;

                                        var swapData = frameEventList.GetMember(swapPos);
                                        if (swapData.id != null)
                                        {
                                            data.id.index = swapPos;
                                            data.id = frameEventList.AddOrUpdateMemberWithStorageComparison(data, false);
                                            data.id.index = swapPos; // do it again incase id reference changed
                                            data.id = frameEventList.AddOrUpdateMemberWithStorageComparison(data, false);

                                            swapData.id.index = pos;
                                            frameEventList.AddOrUpdateMember(swapData, true);

                                            var editRecord = BeginNewAnimationEditRecord(animatable, source);
                                            editRecord?.SetOriginalEventState(_event);
                                            _event.Priority = swapPos;
                                            editRecord?.RecordEventStateEdit(_event);
                                            CommitAnimationEditRecord(editRecord);
                                        }

                                        source?.MarkAsDirty();
                                    }

                                    if (_event.Priority > 0) CustomEditorUtils.SetButtonOnClickActionByName(inst, str_up, MoveUp); else CustomEditorUtils.SetButtonInteractableByName(inst, str_up, false);
                                    _tempEvents.Clear();
                                    if (_event.Priority < source.rawAnimation.GetEventsAtFrame((decimal)_event.TimelinePosition, _tempEvents).Count - 1) CustomEditorUtils.SetButtonOnClickActionByName(inst, str_down, MoveDown); else CustomEditorUtils.SetButtonInteractableByName(inst, str_down, false);
                                    _tempEvents.Clear(); 
                                }

                                foreach(var __event in _orderedEvents) // Add the events to the visible list
                                {
                                    int frameIndex_ = AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)__event.TimelinePosition, source.rawAnimation.framesPerSecond);
                                    if (frameIndex_ != frameIndex) continue;

                                    UIRecyclingList.MemberID memId = null; 
                                    void StartEditing() => OpenAnimationEventEditWindow(animationEventEditWindow, animatable, source, __event, frameEventList, frameEventList.GetMember(memId), mainList);
                                    memId = frameEventList.AddNewMember(__event.Name, StartEditing, false, OnRefreshEvent, __event); 
                                    __event.Priority = memId.index; 
                                }

                                if (source != null)
                                {
                                    void CreateNewEvent()
                                    {
                                        var _event = NewEventAtIndex(frameIndex);
                                        mainList.MarkAsDirty(); // Make sure list refreshes fully
                                        mainList.Refresh();
                                        OpenAnimationEventEditWindow(animationEventEditWindow, animatable, source, _event, null, new UIRecyclingList.MemberData() { name = _event.Name, storage = _event }, mainList);
                                    }
                                    CustomEditorUtils.SetButtonOnClickActionByName(inst, str_addEventToFrame, CreateNewEvent);
                                }

                            }

                            frameEventListData.onRefresh = OnRefreshEventList;
                            frameEventListData.id = mainList.AddOrUpdateMember(frameEventListData, false); 
                        }
                    }
                }
            } 
            void PostRefresh()
            {
                if (!validRefresh) return;
                var subLists = mainList.Container.GetComponentsInChildren<UIRecyclingList>();
                foreach (var subList in subLists) if (subList != mainList) subList.Refresh();
                validRefresh = false;
            }

            mainList.ClearAllListeners();
            mainList.OnRefresh += Refreshed; 
            mainList.AfterRefresh += PostRefresh;
            mainList.Refresh(); 

            if (source != null)
            {
                void CreateNewEvent()
                {
                    var _event = NewEventAtIndex(timelineWindow == null ? 0 : AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)timelineWindow.ScrubPosition, source.GetOrCreateRawData().framesPerSecond));
                    mainList.MarkAsDirty(); // Make sure list refreshes fully
                    mainList.Refresh(); 
                    OpenAnimationEventEditWindow(animationEventEditWindow, animatable, source, _event, null, new UIRecyclingList.MemberData() { name = _event.Name, storage = _event }, mainList); 
                }
                CustomEditorUtils.SetButtonOnClickActionByName(window, str_addEvent, CreateNewEvent);  
            }
        }

        private ImportedAnimatable eventEditWindow_animatable;
        private AnimationSource eventEditWindow_source;
        private CustomAnimation.Event eventEditWindow_event;
        private UIRecyclingList eventEditWindow_list;
        private UIRecyclingList.MemberData eventEditWindow_listMember;
        private UIRecyclingList eventEditWindow_parentList;
        public void RefreshAnimationEventEditWindow(ImportedAnimatable animatable, AnimationSource source, CustomAnimation.Event _event, UIRecyclingList list = null, UIRecyclingList.MemberData listMember = default, UIRecyclingList eventList = null) => RefreshAnimationEventEditWindow(animationEventEditWindow, animatable, source, _event, list, listMember, eventList); 
        public void RefreshAnimationEventEditWindow(RectTransform window, ImportedAnimatable animatable_, AnimationSource source_, CustomAnimation.Event _event_, UIRecyclingList list_ = null, UIRecyclingList.MemberData listMember_ = default, UIRecyclingList parentList_ = null)
        {
            if (window == null || !window.gameObject.activeInHierarchy || source_ == null || _event_ == null) return;
            
            eventEditWindow_animatable = animatable_;
            eventEditWindow_source = source_;
            eventEditWindow_event = _event_;
            eventEditWindow_list = list_;
            eventEditWindow_listMember = listMember_;
            eventEditWindow_parentList = parentList_;

            int frameRate = eventEditWindow_source.rawAnimation == null ? CustomAnimation.DefaultFrameRate : eventEditWindow_source.rawAnimation.framesPerSecond;

            var codeEditor = window.GetComponentInChildren<ICodeEditor>();
            if (codeEditor != null)
            {
                codeEditor.ClearAllListeners(); 

                var popup = window.GetComponentInChildren<UIPopup>();
                if (popup == null) popup = window.GetComponentInParent<UIPopup>();
                if (popup != null)
                {
                    if (popup.OnClose == null) popup.OnClose = new UnityEvent(); else popup.OnClose.RemoveListener(codeEditor.SpoofClose);
                    popup.OnClose.AddListener(codeEditor.SpoofClose);
                }

                codeEditor.Code = string.IsNullOrWhiteSpace(eventEditWindow_event.Source) ? string.Empty : eventEditWindow_event.Source;

                void SetEventCode(string code) => eventEditWindow_event.Source = code;
                codeEditor.ListenForChanges(SetEventCode);
                codeEditor.ListenForClosure(SetEventCode);
            }

            void SetEventName(string name, bool undoable) 
            {
                UndoableEditAnimationSourceData editRecord = null;
                if (undoable)
                {
                    editRecord = BeginNewAnimationEditRecord(eventEditWindow_animatable, eventEditWindow_source);
                    editRecord?.SetOriginalEventState(eventEditWindow_event);
                }

                eventEditWindow_event.Name = name; 
                if (eventEditWindow_list != null)
                {
                    if (eventEditWindow_list.TryGetMember(eventEditWindow_listMember.id, out var tempMem) || eventEditWindow_list.TryGetMemberByStorageComparison(eventEditWindow_listMember, out tempMem)) eventEditWindow_listMember = tempMem;
                    eventEditWindow_listMember.name = name;
                    eventEditWindow_listMember.id = eventEditWindow_list.AddOrUpdateMemberWithStorageComparison(eventEditWindow_listMember); 
                }

                if (editRecord != null)
                {
                    editRecord.RecordEventStateEdit(eventEditWindow_event);
                    CommitAnimationEditRecord(editRecord);
                }

                eventEditWindow_source?.MarkAsDirty();
            }
            void SetEventName2(string name) => SetEventName(name, true);
            CustomEditorUtils.SetInputFieldOnEndEditActionByName(window, str_name, SetEventName2);

            void SetEventFrame(int frame, bool force, bool undoable)
            {
                bool changed = force || AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)eventEditWindow_event.TimelinePosition, frameRate) != frame;
                if (changed)
                {
                    if (force) CustomEditorUtils.SetInputFieldTextByName(window, str_frame, frame.ToString()); // Wasn't changed by input field so update it

                    UndoableEditAnimationSourceData editRecord = null;
                    if (undoable)
                    {
                        editRecord = BeginNewAnimationEditRecord(eventEditWindow_animatable, eventEditWindow_source);
                        editRecord?.SetOriginalEventState(eventEditWindow_event);
                    }

                    bool refreshParent = false;
                    eventEditWindow_event.TimelinePosition = (float)AnimationTimeline.FrameToTimelinePosition(frame, frameRate);
                    if (eventEditWindow_list != null) 
                    {
                        eventEditWindow_list.RemoveMember(eventEditWindow_listMember);
                        eventEditWindow_list.Refresh();
                        if (eventEditWindow_list.Count <= 0) refreshParent = true;                     
                    }
                    if (eventEditWindow_listMember.id != null) eventEditWindow_listMember.id.index = -1;

                    if (eventEditWindow_parentList != null)
                    {
                        eventEditWindow_parentList.MarkAsDirty();  
                        string header = GetFrameHeader(frame);
                        var tempData = eventEditWindow_parentList.FindMember(header);
                        tempData.storage = frame;

                        if (tempData.id == null)
                        {
                            tempData.name = header;
                            tempData.id = eventEditWindow_parentList.AddOrUpdateMemberWithStorageComparison(tempData, true);
                            refreshParent = false;

                            if (tempData.id == null || tempData.id.index < 0)
                            {
                                tempData = eventEditWindow_parentList.FindMember(header); 
                            }
                        }
                        if (eventEditWindow_parentList.TryGetVisibleMemberInstance(tempData, out GameObject inst)) 
                        {
                            eventEditWindow_list = inst.GetComponentInChildren<UIRecyclingList>(true);

                            if (eventEditWindow_list != null)
                            {
                                eventEditWindow_listMember = eventEditWindow_list.AddOrGetMemberWithStorageComparison(eventEditWindow_listMember, true);
                                eventEditWindow_event.Priority = eventEditWindow_listMember.id.index; 
                            }
                        }
                        if (refreshParent) eventEditWindow_parentList.Refresh();
                    }

                    if (editRecord != null)
                    {
                        editRecord.RecordEventStateEdit(eventEditWindow_event);
                        CommitAnimationEditRecord(editRecord);
                    }

                    RefreshAnimationEventKeyframes();
                    eventEditWindow_source?.MarkAsDirty();
                }
            }

            void SetEventFrameFromString(string frameStr)
            {
                if (int.TryParse(frameStr, out int frame)) SetEventFrame(frame, false, true);
            }
            CustomEditorUtils.SetInputFieldOnEndEditActionByName(window, str_frame, SetEventFrameFromString);

            void PromptDelete()
            {
                void Delete()
                {
                    if (eventEditWindow_event != null && eventEditWindow_source != null && eventEditWindow_source.rawAnimation != null && eventEditWindow_source.rawAnimation.events != null)
                    {
                        var editRecord = BeginNewAnimationEditRecord(eventEditWindow_animatable, eventEditWindow_source);
                        editRecord.SetOriginalEvents(eventEditWindow_source.rawAnimation.events);

                        _tempEvents.Clear();
                        _tempEvents.AddRange(eventEditWindow_source.rawAnimation.events);
                        _tempEvents.RemoveAll(i => ReferenceEquals(eventEditWindow_event, i));
                        eventEditWindow_source.rawAnimation.events = _tempEvents.ToArray();
                        _tempEvents.Clear();

                        if (eventEditWindow_parentList != null)
                        {
                            int frame = AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)eventEditWindow_event.TimelinePosition, eventEditWindow_source.rawAnimation.framesPerSecond);
                            string header = GetFrameHeader(frame);
                            var tempData = eventEditWindow_parentList.FindMember(header);
                            tempData.storage = frame;
                            if (eventEditWindow_parentList.TryGetVisibleMemberInstance(tempData, out GameObject inst))
                            {
                                eventEditWindow_list = inst.GetComponentInChildren<UIRecyclingList>(true);    
                            }
                        }

                        editRecord.SetEditedEvents(eventEditWindow_source.rawAnimation.events);
                        CommitAnimationEditRecord(editRecord);
                    }

                    window.gameObject.SetActive(false); 
                    if (eventEditWindow_list != null) 
                    {
                        eventEditWindow_list.RemoveMember(eventEditWindow_listMember);
                        eventEditWindow_list.Refresh();

                        if (eventEditWindow_list.Count <= 0 && eventEditWindow_parentList != null)
                        {
                            eventEditWindow_parentList.Refresh(); 
                        }
                    }

                    RefreshAnimationEventKeyframes();
                    eventEditWindow_source?.MarkAsDirty();  
                }
                ShowPopupConfirmation($"Are you sure you want to delete '{(eventEditWindow_event == null ? "null" : eventEditWindow_event.Name)}'?", Delete);
            }
             
            CustomEditorUtils.SetInputFieldTextByName(window, str_name, eventEditWindow_event.Name);
            CustomEditorUtils.SetButtonOnClickActionByName(window, str_delete, PromptDelete);

            int frameIndex = AnimationTimeline.CalculateFrameAtTimelinePosition((decimal)eventEditWindow_event.TimelinePosition, frameRate);
            if (eventEditWindow_list == null)
            { 
                SetEventFrame(frameIndex, true, false);  
                SetEventName(eventEditWindow_event.Name, false);
            } 
            else
            {
                CustomEditorUtils.SetInputFieldTextByName(window, str_frame, frameIndex.ToString()); 
            }
        }

        #endregion

        #region Bone Grouping

        protected const string _nameTag = "Name";
        protected const string _colorTag = "Color";
        protected const string _showTag = "Show";
        protected const string _hideTag = "Hide";

        public RectTransform boneGroupWindow;
        private readonly List<GameObject> boneGroupWindowInstances = new List<GameObject>();
        public void OpenBoneGroupWindow() 
        {
            if (boneGroupWindow == null) return;

            var window = boneGroupWindow.gameObject;
            window.SetActive(true);
            boneGroupWindow.SetAsLastSibling();

            var pool = window.GetComponentInChildren<PrefabPool>();
            if (pool == null || pool.Prototype == null) return;

            pool.Prototype.SetActive(false); 

            foreach (var inst in boneGroupWindowInstances) if (inst != null) 
                { 
                    pool.Release(inst);
                    inst.SetActive(false);
                }
            boneGroupWindowInstances.Clear();

            var activeObj = ActiveAnimatable;
            if (activeObj == null) return;

            var layout = window.GetComponentInChildren<LayoutGroup>(); 
            if (layout == null) return;

            if (activeObj.animator != null && activeObj.animator.avatar != null)
            {
                for(int a = 0; a < activeObj.animator.avatar.BoneGroupCount; a++)
                {
                    var group = activeObj.animator.avatar.GetBoneGroup(a);
                    if (activeObj.TryGetBoneGroup(group.name, out var localGroup) && pool.TryGetNewInstance(out GameObject inst))
                    {
                        boneGroupWindowInstances.Add(inst); 

                        var instT = inst.transform;
                        inst.SetActive(true);
                        CustomEditorUtils.SetComponentTextByName(inst, _nameTag, group.name); 

                        var colorObj = instT.FindDeepChildLiberal(_colorTag);
                        if (colorObj != null)
                        {
                            var img = colorObj.GetComponentInChildren<Image>();
                            if (img != null) img.color = group.color;
                        }

                        void SetVisibility(bool value)
                        {
                            localGroup.active = value;
                            RefreshBoneGroupVisibility();
                        }

                        var toggle = inst.GetComponentInChildren<Toggle>();
                        if (toggle == null)
                        {
                            var hideObj = instT.FindDeepChildLiberal(_hideTag);
                            if (hideObj == null) continue;
                            var showObj = instT.FindDeepChildLiberal(_showTag);
                            if (showObj == null) continue;

                            CustomEditorUtils.SetButtonOnClickAction(hideObj, () => {
                                SetVisibility(false);
                                if (showObj != null) showObj.gameObject.SetActive(true);
                                hideObj.gameObject.SetActive(false);
                            }); 
                            CustomEditorUtils.SetButtonOnClickAction(showObj, () => {
                                SetVisibility(true);
                                if (hideObj != null) hideObj.gameObject.SetActive(true);  
                                showObj.gameObject.SetActive(false);  
                            });

                            hideObj.gameObject.SetActive(localGroup.active);
                            showObj.gameObject.SetActive(!localGroup.active); 

                        }
                        else
                        {
                            if (toggle.onValueChanged == null) toggle.onValueChanged = new Toggle.ToggleEvent(); else toggle.onValueChanged.RemoveAllListeners();
                            toggle.SetIsOnWithoutNotify(localGroup.active);
                            toggle.onValueChanged.AddListener(SetVisibility);
                        }

                    }
                }
            }
        }

        public void RefreshBoneGroupVisibility() 
        {
            var activeObj = ActiveAnimatable;
            if (activeObj == null || renderedBonesManager == null) return;

            if (activeObj.animator != null && activeObj.animator.avatar != null)
            {
                var ikManager = activeObj.animator.IkManager;
                bool IsBoneVisibleIK(PoseableBone bone, out bool isIkBone, out bool isFkIk)
                {
                    isIkBone = isFkIk = false;
                    if (bone == null || bone.transform == null) return true;

                    bool invert = false;
                    string boneName = bone.name;
                    if (!activeObj.animator.avatar.IsIkBone(boneName))
                    {
                        if (activeObj.animator.avatar.IsIkBoneFkEquivalent(boneName, out var ikBone) && ikBone.type == CustomAvatar.IKBoneType.Target) // Hide fk bone when ik is active (for Target ik bone types only)
                        {
                            isFkIk = true;

                            int ind = renderedBonesManager.FindPoseableBoneIndex(ikBone.name);
                            if (ind >= 0)
                            {
                                bone = renderedBonesManager.poseableBones[ind]; // set to ik equivalent
                                invert = true; // if the ik controller is active this will hide the fk bone
                            }
                        }
                        else return true;
                    } 
                    else
                    {
                        isIkBone = true;
                    }


                    for (int a = 0; a < ikManager.ControllerCount; a++)
                    {
                        var controller = ikManager[a];
                        if (controller == null || !controller.CanBeToggled) continue;  

                        if (controller.IsDependentOn(bone.transform)) return invert ? !controller.IsActive : controller.IsActive;
                    }

                    return true;
                }

                foreach(var bone in renderedBonesManager.poseableBones)
                {
                    if (bone == null || bone.transform == null || !activeObj.animator.avatar.TryGetBoneInfo(bone.name, activeObj.animator.FindBoneTransform, out var boneInfo)) continue;
                    var boneGroup = activeObj.animator.avatar.GetBoneGroup(bone.transform);//activeObj.animator.avatar.GetBoneGroup(boneInfo.boneGroup);
                    bool activate = true;
                    if (activeObj.TryGetBoneGroup(boneGroup.name, out var localBoneGroup)) activate = localBoneGroup.active; 
                    bool visIk = IsBoneVisibleIK(bone, out bool isIkBone, out bool isFkIk);  
                    activate = activate && visIk;
                    bone.SetActive(activate);
                    if (bone.parent >= 0)
                    {
                        var parent = renderedBonesManager.poseableBones[bone.parent];
                        if (parent != null && activeObj.animator.avatar.TryGetBoneInfo(parent.name, activeObj.animator.FindBoneTransform, out boneInfo)) 
                        {
                            boneGroup = activeObj.animator.avatar.GetBoneGroup(parent.transform);//activeObj.animator.avatar.GetBoneGroup(boneInfo.boneGroup);

                            bool activateLeaf = activate;
                            if (activeObj.TryGetBoneGroup(boneGroup.name, out localBoneGroup)) activateLeaf = localBoneGroup.active;
                            if (isIkBone) activateLeaf = activateLeaf && visIk; 

                            parent.SetLeafActive(bone.transform, activateLeaf, isFkIk);  
                        } 
                    }
                }
            }
             
            RefreshRootObjects(); // make any new visible bone objects selectable
        }

        #endregion

        #region IK Posing

        protected const string _activateTag = "Activate";
        protected const string _deactivateTag = "Deactivate";

        protected const string _lockTag = "Lock";
        protected const string _unlockTag = "Unlock";

        public RectTransform ikGroupWindow;
        private readonly List<GameObject> ikGroupWindowInstances = new List<GameObject>();
        public void OpenIKGroupWindow()
        {
            if (ikGroupWindow == null) return;

            var window = ikGroupWindow.gameObject;
            window.SetActive(true);
            ikGroupWindow.SetAsLastSibling(); 

            var pool = window.GetComponentInChildren<PrefabPool>();
            if (pool == null || pool.Prototype == null) return;

            pool.Prototype.SetActive(false);

            foreach (var inst in ikGroupWindowInstances) 
                if (inst != null)
                {
                    pool.Release(inst);
                    inst.SetActive(false);
                }
            ikGroupWindowInstances.Clear();

            var activeObj = ActiveAnimatable;
            if (activeObj == null) return;

            var layout = window.GetComponentInChildren<LayoutGroup>();
            if (layout == null) return;

            if (activeObj.animator != null && activeObj.animator.IkManager != null && activeObj.animator.avatar != null)
            {

                var ikManager = activeObj.animator.IkManager;
                for (int a = 0; a < ikManager.ControllerCount; a++)
                {
                    var ik = ikManager[a];
                    if (ik == null || !ik.CanBeToggled) continue;

                    if (activeObj.TryGetIKGroup(ik.name, out var localGroup) && pool.TryGetNewInstance(out GameObject inst))
                    {
                        ikGroupWindowInstances.Add(inst);

                        var instT = inst.transform;
                        inst.SetActive(true);
                        CustomEditorUtils.SetComponentTextByName(inst, _nameTag, ik.name);

                        void SetActive(bool value)
                        {
                            localGroup.active = value;
                            RefreshIKControllerActivation();
                        }

                        var toggle = inst.GetComponentInChildren<Toggle>();
                        if (toggle == null)
                        {
                            var deactivateObj = instT.FindDeepChildLiberal(_deactivateTag);
                            if (deactivateObj == null) continue;
                            var activateObj = instT.FindDeepChildLiberal(_activateTag);
                            if (activateObj == null) continue;

                            CustomEditorUtils.SetButtonOnClickAction(deactivateObj, () => {
                                SetActive(false);
                                if (activateObj != null) activateObj.gameObject.SetActive(true);
                                deactivateObj.gameObject.SetActive(false);
                            });
                            CustomEditorUtils.SetButtonOnClickAction(activateObj, () => {
                                SetActive(true);
                                if (deactivateObj != null) deactivateObj.gameObject.SetActive(true);
                                activateObj.gameObject.SetActive(false);
                            });

                            deactivateObj.gameObject.SetActive(localGroup.active);
                            activateObj.gameObject.SetActive(!localGroup.active);

                        }
                        else
                        {
                            if (toggle.onValueChanged == null) toggle.onValueChanged = new Toggle.ToggleEvent(); else toggle.onValueChanged.RemoveAllListeners();
                            toggle.SetIsOnWithoutNotify(localGroup.active);
                            toggle.onValueChanged.AddListener(SetActive);
                        }

                        var lockObj = instT.FindDeepChildLiberal(_lockTag);
                        if (lockObj == null) continue;
                        var unlockObj = instT.FindDeepChildLiberal(_unlockTag);
                        if (unlockObj == null) continue;

                        CustomEditorUtils.SetButtonOnClickAction(lockObj, () => {
                            LockTransform(ik.Target);
                            LockTransform(ik.BendGoal);
                            if (unlockObj != null) unlockObj.gameObject.SetActive(true);
                            lockObj.gameObject.SetActive(false);
                        });
                        CustomEditorUtils.SetButtonOnClickAction(unlockObj, () => { 
                            UnlockTransform(ik.Target);
                            UnlockTransform(ik.BendGoal);
                            if (lockObj != null) lockObj.gameObject.SetActive(true);
                            unlockObj.gameObject.SetActive(false);  
                        });

                        bool isLocked = IsTransformLocked(ik.Target);
                        lockObj.gameObject.SetActive(!isLocked);
                        unlockObj.gameObject.SetActive(isLocked);  

                    }
                }
            }
        }

        public void RefreshIKControllerActivation(bool force = false)
        {
            if ((IsPlayingPreview && !force) || CurrentSession == null || renderedBonesManager == null) return;

            foreach (var obj in CurrentSession.importedObjects)
            {
                if (obj == null || obj.animator == null) continue;

                var ikManager = obj.animator.IkManager; 
                if (ikManager == null) continue;

                obj.animator.LateUpdateStep(0); // Make sure the animated FK pose is finalized before reading it
                var animatorBones = obj.animator.Bones;
                if (animatorBones != null && animatorBones.ikBones != null)
                {
                    for (int b = 0; b < animatorBones.ikBones.Length; b++) // IK targets of controllers currently disabled (e.g. by the animation) take on their FK equivalent pose, matching what was seen during playback, before the editor re-activates them. Bend goals are left as keyframed.
                    {
                        var animatorIkBone = animatorBones.ikBones[b];
                        if (animatorIkBone == null || animatorIkBone.avatarBone.type != CustomAvatar.IKBoneType.Target) continue;

                        obj.animator.SyncIKFK(animatorIkBone, b, true, true, true);
                    }
                }

                for(int a = 0; a < ikManager.ControllerCount; a++)
                {
                    var ik = ikManager[a];
                    if (ik == null || !ik.CanBeToggled) continue;

                    bool activate = false;
                    if (obj.TryGetIKGroup(ik.name, out var group)) activate = group.active;

                    ik.SetActive(activate);
                    ik.SetWeight(1);
                    ik.SetPositionWeight(1);
                    ik.SetRotationWeight(1);
                    ik.SetBendGoalWeight(1); 
                    void SetActiveIKTransform(Transform ikTransform)
                    {
                        if (ikTransform == null) return;

                        bool boneVisible = activate;
                        if (boneVisible)
                        {
                            if (obj.animator.avatar != null && obj.animator.avatar.TryGetBoneInfo(ikTransform.name, obj.animator.FindBoneTransform, out var boneInfo))
                            {
                                var boneGroup = obj.animator.avatar.GetBoneGroup(boneInfo.boneGroup);
                                if (obj.TryGetBoneGroup(boneGroup.name, out var localBoneGroup)) boneVisible = localBoneGroup.active;
                            }
                        }

                        var poseableIndex = renderedBonesManager.FindPoseableBoneIndex(ikTransform);
                        if (poseableIndex >= 0) renderedBonesManager.poseableBones[poseableIndex].SetActive(boneVisible);

                        if (obj.animator.avatar != null && obj.animator.avatar.IsIkBone(obj.animator.avatar.Remap(ikTransform.name), out var ikBone) && ikBone.type == CustomAvatar.IKBoneType.Target && !string.IsNullOrWhiteSpace(ikBone.fkParent)) // Hide fk bone when ik is active, and vice versa (for Target ik bone types only)
                        {
                            poseableIndex = renderedBonesManager.FindPoseableBoneIndex(ikBone.fkParent);
                            if (poseableIndex >= 0) renderedBonesManager.poseableBones[poseableIndex].SetActive(group != null ? (!boneVisible && !group.active) : !boneVisible);     
                        }
                    }

                    SetActiveIKTransform(ik.BendGoal);
                    SetActiveIKTransform(ik.Target);
                }
            }

            ForceApplyTransformStateChanges(3);
            IEnumerator Wait() // Prevent any snapping ik from being recorded
            {
                yield return null;
                yield return null;
                ForceApplyTransformStateChanges();
            }
            StartCoroutine(Wait());
             
            RefreshRootObjects(); // make any new visible ik objects selectable
        }

        #endregion

        public RectTransform mirroringWindow;

        #region Audio Syncing

        private const string str_import = "Import";
        private const string str_play = "Play";

        private const string str_addClip = "AddClip";
        private const string str_syncList = "SyncList";
        private const string str_startTime = "StartTime";
        private const string str_mixer = "Mixer";
        private const string str_importAudio = "ImportAudio"; 

        public RectTransform audioSyncingWindow;

        public void OpenAudioSyncingWindow() => OpenAudioSyncingWindow(audioSyncingWindow);
        public void OpenAudioSyncingWindow(RectTransform audioSyncingWindow)
        {
            if (audioSyncingWindow == null) return;

            audioSyncingWindow.gameObject.SetActive(true);
            audioSyncingWindow.SetAsLastSibling();

            RefreshAudioSyncingWindow(audioSyncingWindow);
        }

        public void RefreshAudioSyncingWindow() => RefreshAudioSyncingWindow(audioSyncingWindow);
        public void RefreshAudioSyncingWindow(RectTransform audioSyncingWindow)
        {
            if (audioSyncingWindow == null || !audioSyncingWindow.gameObject.activeSelf) return;

            Transform windowChild = null;

            windowChild = audioSyncingWindow.FindDeepChildLiberal(str_syncList);
            if (windowChild == null) return;

            var syncList = windowChild.GetComponentInChildren<UIRecyclingList>();
            if (syncList == null) return;

            syncList.Clear();

            var audioImportWindow = audioSyncingWindow.FindDeepChildLiberal(str_importAudio);

            var activeSource = CurrentSource;
            if (activeSource != null)
            {

                CustomEditorUtils.SetButtonOnClickActionByName(audioSyncingWindow, str_addClip, () =>
                {
                    activeSource.AddAudioSyncImport(new AnimationSource.AudioSyncImport());
                    RefreshAudioSyncingWindow(audioSyncingWindow);
                });

                activeSource.RemoveAudioSyncImport(null);
                for (int a = 0; a < activeSource.AudioSyncImportsCount; a++)
                {
                    var asi = activeSource.GetAudioSyncImport(a);
                    void OnRefresh(UIRecyclingList.MemberData memberData, GameObject instance)
                    {
                        CustomEditorUtils.SetInputFieldTextByName(instance, str_name, asi.path);
                        CustomEditorUtils.SetInputFieldOnValueChangeActionByName(instance, str_name, (string val) =>
                        {
                            asi.path = val; 
                            activeSource.MarkAsDirty();  
                        });

                        CustomEditorUtils.SetInputFieldTextByName(instance, str_startTime, asi.playTime.ToString());
                        CustomEditorUtils.SetInputFieldOnValueChangeActionByName(instance, str_startTime, (string val) =>
                        {
                            if (float.TryParse(val, out float time)) 
                            { 
                                asi.playTime = time;
                                activeSource.MarkAsDirty();
                            }
                        });

                        CustomEditorUtils.SetInputFieldTextByName(instance, str_mixer, asi.mixerPath);
                        CustomEditorUtils.SetInputFieldOnValueChangeActionByName(instance, str_mixer, (string val) =>
                        {
                            asi.mixerPath = val;
                            activeSource.MarkAsDirty();   
                        });

                        CustomEditorUtils.SetButtonOnClickActionByName(instance, str_import, () =>
                        {
                            if (audioImportWindow != null) OpenAudioImportWindow((RectTransform)audioImportWindow, activeSource, asi, audioSyncingWindow);
                        });
                        CustomEditorUtils.SetButtonOnClickActionByName(instance, str_play, () => PersistentAudioPlayer.Get2DSourceAndPlay(asi.Clip, 1, 1, asi.MixerGroup));
                        CustomEditorUtils.SetButtonOnClickActionByName(instance, str_delete, () =>
                        {
                            activeSource.RemoveAudioSyncImport(asi);
                            RefreshAudioSyncingWindow(audioSyncingWindow); 
                        });
                    }
                    syncList.AddNewMember(asi.path, null, false, OnRefresh, asi);
                }
            }

            syncList.Refresh();

        }

        protected void OpenAudioImportWindow(RectTransform audioImportWindow, AnimationSource source, AnimationSource.AudioSyncImport asi, RectTransform audioSyncingWindow)
        {
            if (audioImportWindow == null) return;

            audioImportWindow.gameObject.SetActive(true); 

            var libraryList = audioImportWindow.GetComponentInChildren<UICategorizedList>(); 
            if (libraryList == null) return;

            libraryList.Clear();
            var internalAudioCollections = ResourceLib.GetAllAudioCollections(); 
            foreach (var library in internalAudioCollections) 
            {
                if (library.ClipCount <= 0) continue;

                var category = libraryList.AddOrGetCategory(library.name); 
                for(int a = 0; a < library.ClipCount; a++)
                {
                    var clip = library.GetAudioClip(a);
                    if (clip == null) continue;

                    libraryList.AddNewListMember(clip.Name, category, () =>
                    {
                        asi.path = clip.Name;
                        source.MarkAsDirty(); 
                        audioImportWindow.gameObject.SetActive(false);
                        RefreshAudioSyncingWindow(audioSyncingWindow);  
                    });
                }
            }

        }

        protected static void PlayAudioSyncImports(AnimationSource source, float prevTime, float currentTime, float deltaTime)
        {
            try
            {
                float timeDelta = currentTime - prevTime;
                if (timeDelta == 0 || deltaTime == 0) return; 

                bool reversing = timeDelta < 0;

                for (int a = 0; a < source.AudioSyncImportsCount; a++)
                {
                    var asi = source.GetAudioSyncImport(a);
                    if (asi == null || asi.Clip == null/* || (!reversing && (prevTime != 0 || asi.playTime != 0) && (prevTime >= asi.playTime || currentTime < asi.playTime)) || (reversing && (prevTime <= asi.playTime || currentTime > asi.playTime))*/) continue;

                    if (asi.sourceClaim == null || !asi.sourceClaim.IsValid) asi.sourceClaim = PersistentAudioPlayer.Get2DSourceAndPlay(asi.Clip, 1, 1, asi.MixerGroup);

                    /*
                    if (reversing)
                    {
                        asi.sourceClaim.Source.pitch = -1;
                        asi.sourceClaim.Source.timeSamples = asi.sourceClaim.Source.clip.samples - 1;
                    }

                    asi.sourceClaim.Source.time = asi.sourceClaim.Source.time + (currentTime - asi.playTime);
                    */
                    
                    asi.sourceClaim.Source.pitch = timeDelta / deltaTime;             

                    if (currentTime >= asi.playTime)   
                    {
                        if (!asi.sourceClaim.Source.isPlaying)
                        {
                            asi.sourceClaim.Source.clip = asi.Clip; 
                            asi.sourceClaim.Source.Play();
                        }
                    } 
                    else
                    {
                        asi.sourceClaim.Source.Pause();
                    }
                    asi.sourceClaim.Source.timeSamples = Mathf.Clamp(Mathf.FloorToInt(((currentTime - asi.playTime) / asi.Clip.length) * asi.Clip.samples), 0, asi.Clip.samples - 1);     
                }
            } 
            catch(Exception ex)
            {
                swole.LogError(ex);
            }
        }
        protected static void PauseAudioSyncImports(AnimationSource source)
        {
            try
            {
                if (source == null) return;

                for (int a = 0; a < source.AudioSyncImportsCount; a++)
                {
                    var asi = source.GetAudioSyncImport(a);
                    if (asi == null || asi.sourceClaim == null || !asi.sourceClaim.IsValid) continue; 

                    asi.sourceClaim.Source.Pause();
                }
            }
            catch (Exception ex)
            {
                swole.LogError(ex);
            }
        }
        protected static void StopAudioSyncImports(AnimationSource source)
        {
            try
            {
                if (source == null) return; 

                for (int a = 0; a < source.AudioSyncImportsCount; a++)
                {
                    var asi = source.GetAudioSyncImport(a);
                    if (asi == null || asi.sourceClaim == null) continue;

                    asi.sourceClaim.Release();
                    asi.sourceClaim = null;
                }
            }
            catch (Exception ex)
            {
                swole.LogError(ex);
            }
        }

        #endregion

        #region Camera Settings

        private const string str_mode = "mode";
        private const string str_speed = "speed";
        private const string str_fov = "fov";

        public RectTransform cameraSettingsWindow;

        [Serializable]
        public enum CameraMode
        {
            Editor, Game
        }

        [Serializable]
        public struct CameraSettings
        {
            public CameraMode mode;
            public float fieldOfView;
            public float speed;

            public override bool Equals(object obj)
            {
                if (obj is CameraSettings settings) return this == settings;
                return base.Equals(obj);
            }

            public override int GetHashCode() => base.GetHashCode();

            public static bool operator ==(CameraSettings settA, CameraSettings settB) 
            {
                if (settA.mode != settB.mode) return false;
                if (settA.fieldOfView != settB.fieldOfView) return false;
                if (settA.speed != settB.speed) return false;

                return true;
            }
            public static bool operator !=(CameraSettings settA, CameraSettings settB) => !(settA == settB);
        }

        public void SetCameraMode(CameraMode mode)
        {
            var settings = GetCameraSettings();
            settings.mode = mode;
            SetCameraSettings(settings);
        }
        public void SetCameraMode(string mode)
        {
            if (Enum.TryParse<CameraMode>(mode, true, out var val)) SetCameraMode(val); 
        }

        public void SetCameraSpeed(float speed)
        {
            var settings = GetCameraSettings();
            settings.speed = speed;
            SetCameraSettings(settings);
        }
        public void SetCameraSpeed(string speed)
        {
            if (float.TryParse(speed, out var val)) SetCameraSpeed(val);
        }

        public void SetCameraFOV(float fieldOfView)
        {
            var settings = GetCameraSettings();
            settings.fieldOfView = fieldOfView;
            SetCameraSettings(settings);
        }
        public void SetCameraFOV(string fieldOfView)
        {
            if (float.TryParse(fieldOfView, out var val)) SetCameraFOV(val); 
        }

        public void OpenCameraSettingsWindow(RectTransform window)
        {
            var sesh = CurrentSession;
            if (sesh == null) return;

            window.gameObject.SetActive(true);
            SyncCameraSettingsWindow(window, CurrentSession.CameraSettings);
        }
        public void SyncCameraSettingsWindow(RectTransform window, CameraSettings settings)
        {
            if (window != null)
            {
                var mode = window.FindDeepChildLiberal(str_mode);
                if (mode != null)
                {
                    var dropdown = mode.GetComponentInChildren<UIDynamicDropdown>(true);
                    if (dropdown != null) dropdown.SetSelectionText(settings.mode.ToString().ToLower(), false);
                }

                CustomEditorUtils.SetInputFieldTextByName(window, str_speed, settings.speed.ToString(), true, true);
                CustomEditorUtils.SetInputFieldTextByName(window, str_fov, settings.fieldOfView.ToString(), true, true);
            }
        }
        public void SetCameraSettings(CameraSettings settings)
        {
            if (settings.speed <= 0) settings.speed = 1;
            if (settings.fieldOfView <= 0) settings.fieldOfView = CameraProxy._defaultFieldOfView;

            if (runtimeEditor != null)
            {
                runtimeEditor.CameraSpeed = settings.speed;
                runtimeEditor.CameraFOV = settings.fieldOfView;
            }

            var session = CurrentSession;
            if (session != null) session.CameraSettings = settings;

            SyncCameraSettingsWindow(cameraSettingsWindow, settings); 
        }
        public CameraSettings GetCameraSettings()
        {
            var session = CurrentSession;
            if (session != null)
            {
               return session.CameraSettings;
            }

            return new CameraSettings() { fieldOfView = CameraProxy._defaultFieldOfView, speed = 1 };
        }

        #endregion

        #region Misc Settings

        public Button floorOnButton;
        public Button floorOffButton;
        
        public void SetMiscSettings(Session.MiscSettings settings)
        {
            if (floorOnButton != null) floorOnButton.gameObject.SetActive(!settings.hideFloor); 
            if (floorOffButton != null) floorOffButton.gameObject.SetActive(settings.hideFloor);
            if (floorTransform != null) floorTransform.gameObject.SetActive(!settings.hideFloor);

            var session = CurrentSession;
            if (session != null) session.Settings = settings;
        }
        public Session.MiscSettings GetSetMiscSettings()
        {
            var session = CurrentSession;
            if (session != null)
            {
                return session.Settings;
            }
            
            return Session.MiscSettings.Default;
        }

        #endregion

        [Header("Elements")]
        public GameObject playModeDropdownRoot;
        public GameObject keyframePrototype;
        protected PrefabPool keyframePool;
        [Range(0, 1)]
        public float keyframeAnchorY = 0.5f; 

        public RectTransform contextMenuMain;
        public const string _moveUpContextMenuOptionName = "MoveUp";
        public const string _moveDownContextMenuOptionName = "MoveDown";
        public const string _editPhysiqueContextMenuOptionName = "EditPhysique";
        public const string _editSettingsContextMenuOptionName = "EditSettings";
        public const string _alignToViewContextMenuOptionName = "AlignToView";
        public const string _alignViewContextMenuOptionName = "AlignView";
        public const string _deleteMenuOptionName = "Delete";
        public const string _addMarkerMenuOptionName = "AddMarker";
        public const string _addMarkerHereOptionName = "AddMarkerHere";
        
        public void OpenContextMenuMain() => OpenContextMenuMain(CursorProxy.ScreenPosition);
        public void OpenContextMenuMain(Vector3 cursorScreenPosition)
        {
            if (contextMenuMain == null) return;

            contextMenuMain.gameObject.SetActive(true);

            var canvas = contextMenuMain.GetComponentInParent<Canvas>(true);
            contextMenuMain.position = canvas.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(canvas, cursorScreenPosition));

            var menuTransform = contextMenuMain.transform;
            for(int a = 0; a < menuTransform.childCount; a++)
            {
                var child = menuTransform.GetChild(a);
                child.gameObject.SetActive(false);
            }
        }

        public GameObject boneDropdownListRoot;
        protected UIRecyclingList boneDropdownList;
        public UIRecyclingList BoneDropdownList
        {
            get
            {
                if (boneDropdownList == null) boneDropdownList = boneDropdownListRoot == null ? null : boneDropdownListRoot.GetComponentInChildren<UIRecyclingList>(true);
                return boneDropdownList;
            }
        }
        public void RefreshBoneDropdown()
        {
            if (BoneDropdownList == null || !BoneCurveDropdownList.gameObject.activeSelf) return;
            boneDropdownList.Clear();

            var activeAnimator = ActiveAnimator;

            for (int a = 0; a < renderedBonesManager.poseableBones.Count; a++)
            {
                int i = a;
                var bone = renderedBonesManager.poseableBones[a];
                if (bone.transform == null) continue;
                boneDropdownList.AddNewMember(bone.name, () => SetSelectedBoneInUI(i));  
            }
            boneDropdownList.Refresh();

            string selectedBoneName = "null";
            if (selectedBoneUI >= 0 && selectedBoneUI < renderedBonesManager.poseableBones.Count) 
            {
                var bone = renderedBonesManager.poseableBones[selectedBoneUI];
                if (bone != null && bone.transform != null) selectedBoneName = bone.name; 
            }
            SetComponentTextByName(boneDropdownListRoot, _currentTextObjName, selectedBoneName);
        }

        public GameObject boneCurveDropdownListRoot;
        protected UIRecyclingList boneCurveDropdownList;
        public UIRecyclingList BoneCurveDropdownList
        {
            get
            {
                if (boneCurveDropdownList == null) boneCurveDropdownList = boneCurveDropdownListRoot == null ? null : boneCurveDropdownListRoot.GetComponentInChildren<UIRecyclingList>(true);
                return boneCurveDropdownList;
            }
        }
        [Serializable]
        public enum TransformProperty
        {
            localPosition_x, localPosition_y, localPosition_z, localRotation_x, localRotation_y, localRotation_z, localRotation_w, localScale_x, localScale_y, localScale_z
        }
        protected TransformProperty selectedTransformPropertyUI;
        public void SetSelectedTransformPropertyUI(TransformProperty property)
        {
            selectedTransformPropertyUI = property;
            SetComponentTextByName(boneCurveDropdownListRoot, _currentTextObjName, property.ToString());
            RefreshTimeline();
        }
        public void RefreshBoneCurveDropdown()
        {
            if (BoneCurveDropdownList == null) return;
            boneCurveDropdownList.Clear();
            
            boneCurveDropdownList.AddNewMember(TransformProperty.localPosition_x.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localPosition_x));
            boneCurveDropdownList.AddNewMember(TransformProperty.localPosition_y.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localPosition_y));
            boneCurveDropdownList.AddNewMember(TransformProperty.localPosition_z.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localPosition_z));

            boneCurveDropdownList.AddNewMember(TransformProperty.localRotation_x.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localRotation_x));
            boneCurveDropdownList.AddNewMember(TransformProperty.localRotation_y.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localRotation_y));
            boneCurveDropdownList.AddNewMember(TransformProperty.localRotation_z.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localRotation_z));
            boneCurveDropdownList.AddNewMember(TransformProperty.localRotation_w.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localRotation_w));

            boneCurveDropdownList.AddNewMember(TransformProperty.localScale_x.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localScale_x));
            boneCurveDropdownList.AddNewMember(TransformProperty.localScale_y.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localScale_y));
            boneCurveDropdownList.AddNewMember(TransformProperty.localScale_z.ToString(), () => SetSelectedTransformPropertyUI(TransformProperty.localScale_z));

            boneCurveDropdownList.Refresh();

            SetComponentTextByName(boneCurveDropdownListRoot, _currentTextObjName, selectedTransformPropertyUI.ToString());
        }
        public void RefreshBoneCurveDropdowns()
        {
            RefreshBoneDropdown();
            RefreshBoneCurveDropdown();
        }

        protected int selectedBoneUI;
        public int SelectedBoneUI
        {
            get => selectedBoneUI;
            set => SetSelectedBoneInUI(value);
        }
        protected const string _currentTextObjName = "Current-Text"; 
        public void SetSelectedBoneInUI(int index)
        {
            selectedBoneUI = index;

            if (boneDropdownListRoot != null)
            {
                string boneName = "null";
                if (renderedBonesManager.poseableBones != null && index >= 0 && index < renderedBonesManager.poseableBones.Count)
                {
                    var bone = renderedBonesManager.poseableBones[index];
                    if (bone != null) boneName = bone.name;
                }
                SetComponentTextByName(boneDropdownListRoot, _currentTextObjName, boneName); 
            }

            RefreshTimeline(); 
        }

        public GameObject boneGroupDropdownListRoot;
        protected UIRecyclingList boneGroupDropdownList;
        public UIRecyclingList BoneGroupDropdownList
        {
            get
            {
                if (boneGroupDropdownList == null) boneGroupDropdownList = boneGroupDropdownListRoot == null ? null : boneGroupDropdownListRoot.GetComponentInChildren<UIRecyclingList>(true);
                return boneGroupDropdownList;
            }
        }
        [Serializable]
        public enum BoneKeyGroup
        {
            All, LocalPosition, LocalRotation, LocalScale
        }
        protected BoneKeyGroup selectedBoneKeyGroupUI;
        public void SetSelectedBoneKeyGroupUI(BoneKeyGroup group)
        {
            selectedBoneKeyGroupUI = group;
            SetComponentTextByName(boneGroupDropdownListRoot, _currentTextObjName, group.ToString());
            RefreshTimeline();
        }
        public void RefreshBoneKeyGroupDropdown()
        {
            if (BoneGroupDropdownList == null) return;
            boneGroupDropdownList.Clear();

            boneGroupDropdownList.AddNewMember(BoneKeyGroup.All.ToString(), () => SetSelectedBoneKeyGroupUI(BoneKeyGroup.All));
            boneGroupDropdownList.AddNewMember(BoneKeyGroup.LocalPosition.ToString(), () => SetSelectedBoneKeyGroupUI(BoneKeyGroup.LocalPosition));
            boneGroupDropdownList.AddNewMember(BoneKeyGroup.LocalRotation.ToString(), () => SetSelectedBoneKeyGroupUI(BoneKeyGroup.LocalRotation));
            boneGroupDropdownList.AddNewMember(BoneKeyGroup.LocalScale.ToString(), () => SetSelectedBoneKeyGroupUI(BoneKeyGroup.LocalScale));

            boneGroupDropdownList.Refresh();

            SetComponentTextByName(boneGroupDropdownListRoot, _currentTextObjName, selectedBoneKeyGroupUI.ToString());
        }
        public void RefreshBoneKeyDropdowns()
        {
            RefreshBoneDropdown();
            RefreshBoneKeyGroupDropdown();
        }

        public GameObject propertyDropdownListRoot;
        protected UIRecyclingList propertyDropdownList;
        public UIRecyclingList PropertyDropdownList
        {
            get
            {
                if (propertyDropdownList == null) propertyDropdownList = propertyDropdownListRoot == null ? null : propertyDropdownListRoot.GetComponentInChildren<UIRecyclingList>(true);
                return propertyDropdownList;
            }
        }

        public void RefreshPropertyDropdown()
        {
            if (PropertyDropdownList == null) return;
            propertyDropdownList.Clear();

            var animatable = ActiveAnimatable;

            if (animatable != null)
            {
                /*if (animatable.animator != null)
                {
                    if (animatable.animator.IkManager != null)
                    {
                        var ikProxy = animatable.animator.IkManager.GetComponent<IKControlProxy>();
                        if (ikProxy != null) 
                        {
                            var proxyType = ikProxy.GetType();
                            var props = proxyType.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                            foreach (var prop in props)
                            {
                                if (prop == null || !Attribute.IsDefined(prop, typeof(AnimatablePropertyAttribute))) continue; 

                                var attr = (AnimatablePropertyAttribute)Attribute.GetCustomAttribute(prop, typeof(AnimatablePropertyAttribute));

                                string displayName = ikPropertyPrefix + prop.Name;
                                string id = $"{IAnimator._animatorTransformPropertyStringPrefix}.{proxyType.Name}.{prop.Name}"; 
                                propertyDropdownList.AddNewMember(displayName, () => SetSelectedComponentPropertyUI(displayName, id));

                                string lower_name = prop.Name.ToLower();
                                if (attr.hasDefaultValue) 
                                { 
                                    propertyValueDefaults[id] = attr.defaultValue; 
                                }
                                else
                                {
                                    propertyValueDefaults[id] = attr.defaultValue;
                                }
                            }
                        }
                    }

                    var flexProxy = animatable.animator.GetComponent<MuscleFlexProxy>();
                    if (flexProxy != null)
                    {
                        var props = flexProxy.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                        //string prefix = flexPropertyPrefix.ToLower();
                        foreach(var prop in props)
                        {
                            if (prop == null || !Attribute.IsDefined(prop, typeof(AnimatablePropertyAttribute))) continue;
                            //int prefixStart = prop.Name.ToLower().IndexOf(prefix); 
                            //if (prefixStart < 0) continue;
                            string displayName = prop.Name;//.Substring(prefixStart + prefix.Length);
                            string id = $"{IAnimator._animatorTransformPropertyStringPrefix}.{nameof(MuscleFlexProxy)}.{prop.Name}";
                            propertyDropdownList.AddNewMember(displayName, () => SetSelectedComponentPropertyUI(displayName, id));
                        }
                    }
                }*/
                for (int a = 0; a < animatable.AnimatablePropertyCount; a++)  
                {
                    var prop = animatable.GetAnimatableProperty(a);
                    if (string.IsNullOrWhiteSpace(prop.id)) continue;

                    string displayName = string.IsNullOrWhiteSpace(prop.displayName) ? prop.id : prop.displayName;
                    propertyDropdownList.AddNewMember(displayName, () => SetSelectedComponentPropertyUI(displayName, prop.id));
                }
            }
            
            propertyDropdownList.Refresh();

            SetComponentTextByName(propertyDropdownListRoot, _currentTextObjName, string.IsNullOrWhiteSpace(selectedPropertyUI) ? "null" : selectedPropertyUI);
        }
        protected string selectedPropertyUI;
        protected string selectedPropertyId;
        public void SetSelectedComponentPropertyUI(string displayName, string id)
        {
            selectedPropertyUI = displayName;
            selectedPropertyId = id;
            SetComponentTextByName(propertyDropdownListRoot, _currentTextObjName, string.IsNullOrWhiteSpace(selectedPropertyUI) ? "null" : selectedPropertyUI);
            RefreshTimeline();
        }

        public static AnimationCurve DefaultLinearTimeCurve = AnimationCurve.Linear(0, 0, 1, 1);
        public UIAnimationCurveRenderer curveRenderer;
        public void RefreshCurveRenderer(bool rebuild=false)
        {
            if (curveRenderer == null) return;

            if (timelineWindow != null)
            {
                float start = 0;
                float end = timelineWindow.Length;

                if (editMode != EditMode.GLOBAL_TIME && curveRenderer.curve != null && curveRenderer.curve.length > 1)
                {
                    var keyStart = curveRenderer.curve[0];
                    var keyEnd = curveRenderer.curve[curveRenderer.curve.length - 1];

                    start = keyStart.time;
                    end = keyEnd.time;
                }

                float p1 = timelineWindow.GetVisibleTimelineNormalizedPosition(start);
                float p2 = timelineWindow.GetVisibleTimelineNormalizedPosition(end);

                var rT = curveRenderer.RectTransform;
                rT.anchorMin = new Vector2(p1, 0);
                rT.anchorMax = new Vector2(p2, 1);
                var sizeDelta = rT.sizeDelta;
                sizeDelta.x = 0;
                rT.sizeDelta = sizeDelta;
                var pos = rT.anchoredPosition3D;
                pos.x = 0;
                rT.anchoredPosition3D = pos;
            }

            if (rebuild) curveRenderer.Rebuild();
        }
        public void RefreshTimeline() 
        {
            if (timelineWindow == null) return;

            var animatable = ActiveAnimatable;
            bool flag = animatable == null || animatable.editIndex < 0 || animatable.animationBank == null || animatable.editIndex >= animatable.animationBank.Count;
            var source = flag ? null : animatable.animationBank[animatable.editIndex];
            flag = flag || source == null;

            if (!flag) timelineWindow.SetLength(source.timelineLength, false);

            var anim = flag ? null : source.rawAnimation;
            flag = flag || anim == null;

            if (flag || editMode == EditMode.GLOBAL_TIME || editMode == EditMode.ANIMATION_EVENTS)
            {
                timelineWindow.SetTimeCurve(null);
            }
            else
            {
                timelineWindow.SetTimeCurve(!useTimeCurve || anim.timeCurve == null || anim.timeCurve.length <= 0 ? DefaultLinearTimeCurve : anim.timeCurve);  
            }

            switch (editMode)
            {
                case EditMode.GLOBAL_TIME:
                    if (curveRenderer != null)
                    {
                        curveRenderer.gameObject.SetActive(true);
                        curveRenderer.SetLineColor(globalTimeCurveColor);
                        curveRenderer.curve = timelineWindow.TimeCurve;
                        RedrawAllCurves();

                        if (anim != null)
                        {
                            SetButtonOnClickAction(curveRenderer.gameObject, () =>
                            {
                                if (anim.timeCurve == null || anim.timeCurve.length <= 0) 
                                { 
                                    curveRenderer.curve = timelineWindow.TimeCurve = anim.timeCurve = EditableAnimationCurve.Linear(0, 0, 1, 1);// AnimationCurve.Linear(0, 0, 1, 1);
                                    source.MarkAsDirty(); 
                                }
                                StartEditingCurve(anim.timeCurve, true, true);
                            });
                        } 
                        else
                        {
                            SetButtonOnClickAction(curveRenderer.gameObject, null, true, true, false);
                        }
                    }
                    break;
                case EditMode.ALL_KEYS:
                case EditMode.ALL_BONE_KEYS:
                case EditMode.ALL_PROPERTY_KEYS:
                    if (curveRenderer != null)
                    {
                        curveRenderer.gameObject.SetActive(false);
                        SetButtonOnClickAction(curveRenderer.gameObject, null, true, true, false); 
                    }
                    break;
                case EditMode.SELECTED_BONE_KEYS:
                case EditMode.BONE_KEYS:
                    RefreshBoneKeyDropdowns();
                    if (curveRenderer != null)
                    {
                        curveRenderer.gameObject.SetActive(false);
                        SetButtonOnClickAction(curveRenderer.gameObject, null, true, true, false);
                    }
                    break;
                case EditMode.BONE_CURVES:
                    RefreshBoneCurveDropdowns();
                    if (curveRenderer != null)
                    {
                        flag = selectedBoneUI >= 0 && selectedBoneUI < renderedBonesManager.poseableBones.Count && animatable != null && source != null;
                        var bone = flag ? renderedBonesManager.poseableBones[selectedBoneUI] : null;
                        flag = flag && bone != null && bone.transform != null; 
                        if (flag)
                        {
                            AnimationUtils.GetOrCreateTransformCurve(out var transformCurve, bone.name, source.GetOrCreateRawData(), animatable.RestPose);

                            curveRenderer.gameObject.SetActive(true);
                            curveRenderer.SetLineColor(rawCurveColor);

                            EditableAnimationCurve animCurve = null;
                            if (transformCurve != null && typeof(TransformCurve).IsAssignableFrom(transformCurve.GetType()))
                            {
                                TransformCurve transformCurve_ = (TransformCurve)transformCurve;
                                switch (selectedTransformPropertyUI)
                                {
                                    case TransformProperty.localPosition_x:
                                        animCurve = transformCurve_.localPositionCurveX;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localPositionCurveX = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localPosition_y:
                                        animCurve = transformCurve_.localPositionCurveY;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localPositionCurveY = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localPosition_z:
                                        animCurve = transformCurve_.localPositionCurveZ;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localPositionCurveZ = animCurve;
                                        }
                                        break;

                                    case TransformProperty.localRotation_x:
                                        animCurve = transformCurve_.localRotationCurveX;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localRotationCurveX = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localRotation_y:
                                        animCurve = transformCurve_.localRotationCurveY;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localRotationCurveY = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localRotation_z:
                                        animCurve = transformCurve_.localRotationCurveZ;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localRotationCurveZ = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localRotation_w:
                                        animCurve = transformCurve_.localRotationCurveW;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localRotationCurveW = animCurve;
                                        }
                                        break;

                                    case TransformProperty.localScale_x:
                                        animCurve = transformCurve_.localScaleCurveX;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localScaleCurveX = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localScale_y:
                                        animCurve = transformCurve_.localScaleCurveY;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localScaleCurveY = animCurve;
                                        }
                                        break;
                                    case TransformProperty.localScale_z:
                                        animCurve = transformCurve_.localScaleCurveZ;
                                        if (animCurve == null)
                                        {
                                            animCurve = new EditableAnimationCurve();
                                            transformCurve_.localScaleCurveZ = animCurve;
                                        }
                                        break;
                                }
                            } 

                            curveRenderer.curve = animCurve;
                            RedrawAllCurves();

                            if (animCurve != null)
                            {
                                SetButtonOnClickAction(curveRenderer.gameObject, () =>
                                {
                                    StartEditingCurve(animCurve, true, true);
                                });
                            }
                            else
                            {
                                SetButtonOnClickAction(curveRenderer.gameObject, null, true, true, false);
                            }
                        } 
                        else
                        {
                            curveRenderer.curve = null;
                            RedrawAllCurves();
                            curveRenderer.gameObject.SetActive(false);
                        }
                    }
                    break;
                case EditMode.PROPERTY_CURVES:
                    RefreshPropertyDropdown();
                    if (curveRenderer != null)
                    {
                        flag = !string.IsNullOrWhiteSpace(selectedPropertyId) && animatable != null && source != null;
                        if (flag)
                        {
                            AnimationUtils.GetOrCreatePropertyCurve(out var propertyCurve, selectedPropertyId, source.GetOrCreateRawData(), animatable.RestPose);  

                            curveRenderer.gameObject.SetActive(true);
                            curveRenderer.SetLineColor(rawCurveColor);

                            EditableAnimationCurve animCurve = null;
                            if (propertyCurve != null && typeof(PropertyCurve).IsAssignableFrom(propertyCurve.GetType()))
                            {
                                PropertyCurve propertyCurve_ = (PropertyCurve)propertyCurve;
                                animCurve = propertyCurve_.propertyValueCurve;
                                if (animCurve == null)
                                {
                                    animCurve = new EditableAnimationCurve();
                                    propertyCurve_.propertyValueCurve = animCurve;
                                }
                            }

                            curveRenderer.curve = animCurve;
                            RedrawAllCurves();

                            if (animCurve != null)
                            {
                                SetButtonOnClickAction(curveRenderer.gameObject, () =>
                                {
                                    StartEditingCurve(animCurve, true, true); 
                                });
                            }
                            else
                            {
                                SetButtonOnClickAction(curveRenderer.gameObject, null);
                            }
                        }
                        else
                        {
                            curveRenderer.curve = null;
                            RedrawAllCurves();
                            curveRenderer.gameObject.SetActive(false);
                        }
                    }
                    break;
                case EditMode.ANIMATION_EVENTS:
                    if (curveRenderer != null)
                    {
                        SetButtonOnClickAction(curveRenderer.gameObject, OpenAnimationEventsWindow); // Use curve renderer object as a button to open animation event window, even though we're not rendering a curve.

                        curveRenderer.curve = null;
                        RedrawAllCurves();
                        curveRenderer.gameObject.SetActive(true);
                    }
                    break;
            }

            RefreshKeyframes();
        }
        protected void OnSetTimelineSize()
        {
            RefreshCurveRenderer(false);
            RefreshKeyframePositions();
        }
        protected void OnSetTimelineLength(float length)
        {
            RefreshKeyframes();

            var source = CurrentSource;
            if (source != null) 
            { 
                source.timelineLength = length;
                source.MarkAsDirty();
            }
        }

        protected void StartEditingCurve(EditableAnimationCurve curve, bool notifyListeners = true, bool undoable=false)
        {
            if (curve == null) return;
            var editor = CurveEditor;
            if (editor == null) return;

            if (undoable) RecordRevertibleAction(new UndoableStartEditingCurve() { editor = this, curve = curve });
            if (curveEditorWindow != null)
            {
                ignoreUndoHistoryRecording = 2;
                curveEditorWindow.gameObject.SetActive(true);
                ignoreUndoHistoryRecording = 0;
                var popup = curveEditorWindow.GetComponent<UIPopup>();
                if (popup != null)
                {
                    if (popup.OnClose == null) popup.OnClose = new UnityEvent(); else popup.OnClose.RemoveAllListeners();
                    popup.OnClose.AddListener(() => StopEditingCurve(true));
                }
            }
            //if (editor.Curve == curve.Instance) return;
            if (editor is SwoleCurveEditor swoleCurveEditor) 
            {
                ignoreUndoHistoryRecording = 2;
                swoleCurveEditor.SetCurve(curve, notifyListeners);
                ignoreUndoHistoryRecording = 0;
            }
            else
            {
                ignoreUndoHistoryRecording = 3;
                editor.SetCurve(curve);
                editor.SetState(curve, false, true);
                ignoreUndoHistoryRecording = 0;
            }
        }
        protected void StopEditingCurve(bool undoable = false)
        {
            if (curveEditorWindow != null) 
            {
                if (undoable && CurveEditor != null) 
                {
                    if (curveEditor is SwoleCurveEditor sce && sce.EditableCurve != null)
                    {
                        RecordRevertibleAction(new UndoableStopEditingCurve(this, sce.EditableCurve)); 
                    }
                    else
                    {
                        RecordRevertibleAction(new UndoableStopEditingCurve(this, new EditableAnimationCurve(curveEditor.CurrentState, curveEditor.Curve)));
                    }
                }
                curveEditorWindow.gameObject.SetActive(false); 
            }
            lastEditedCurve = null; 
        }

        [SerializeField]
        protected RectTransform keyContainerTransform;
        public RectTransform KeyContainerTransform
        {
            get
            {
                if (keyContainerTransform == null) 
                {
                    if (timelineWindow != null) keyContainerTransform = timelineWindow.ContainerTransform;
                    if (keyContainerTransform == null) keyContainerTransform = gameObject.AddOrGetComponent<RectTransform>();
                }
                return keyContainerTransform;
            }
        }

        public GameObject loopButton;
        public GameObject timeCurveButton; 
        public GameObject recordButton;
        public GameObject playButton;
        public GameObject pauseButton;
        public GameObject stopButton;
        public GameObject firstFrameButton;
        public GameObject prevFrameButton;
        public GameObject nextFrameButton;
        public GameObject lastFrameButton;

        public GameObject undoButton;
        public GameObject redoButton;

        public RectTransform progressBar;
        private UIProgressBar progressBarComp;
        public void SetVisualAnimationBakeProgress(float progress)
        {
            if (progressBar == null) return;

            if (progressBarComp == null) progressBarComp = progressBar.GetComponentInChildren<UIProgressBar>();
            if (progressBarComp == null) return;

            progressBarComp.SetProgress(progress);
        }

        [Header("Bone Rendering")]
        public int boneOverlayLayer = 29; 

        public GameObject boneRootPrototype;
        public GameObject boneLeafPrototype;

        [Header("Events"), SerializeField]
        private UnityEvent OnSetupSuccess = new UnityEvent();
        [SerializeField]
        private UnityEvent OnSetupFail = new UnityEvent();

        [Header("Misc")]
        public Transform floorTransform;
        public void SetFloorVisibility(bool visible)
        {
            var settings = GetSetMiscSettings();
            settings.hideFloor = !visible;
            SetMiscSettings(settings);
        }

        public Color globalTimeCurveColor = Color.white;
        public Color rawCurveColor = Color.white;

        public Color keyColor = Color.white;
        public Color selectedKeyColor = Color.cyan;

        public Text setupErrorTextOutput;
        public TMP_Text setupErrorTextOutputTMP;

        public Sprite icon_humanoidRig;
        public Sprite icon_mechanicalRig;

        protected Sprite GetRigIcon(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return null;
            if (System.Enum.TryParse<AnimatableAsset.ObjectType>(type, true, out var typeE))
            {
                GetRigIcon(typeE);
            }

            return null;
        }
        protected Sprite GetRigIcon(AnimatableAsset.ObjectType type)
        {
            switch (type)
            {
                case AnimatableAsset.ObjectType.Humanoid:
                    return icon_humanoidRig;

                case AnimatableAsset.ObjectType.Mechanical:
                    return icon_mechanicalRig;
            }

            return null;
        }

        protected void ShowSetupError(string msg)
        {

            if (setupErrorTextOutput != null)
            {
                setupErrorTextOutput.gameObject.SetActive(true);
                setupErrorTextOutput.enabled = true;
                setupErrorTextOutput.text = msg;
            }

            if (setupErrorTextOutputTMP != null)
            {
                setupErrorTextOutputTMP.gameObject.SetActive(true);
                setupErrorTextOutputTMP.enabled = true;
                setupErrorTextOutputTMP.text = msg;
            }

        }

        protected EditableAnimationCurve lastEditedCurve;

        protected bool initialized;
        public bool IsInitialized => initialized;

        protected virtual void Awake()
        {

            swole.Register(this);

            void FailSetup(string msg)
            {
                swole.LogError(msg); 
                OnSetupFail?.Invoke();
                ShowSetupError(msg);
                Destroy(this);
            }

            if (animatableImporterWindow == null)
            {
                FailSetup($"Animatable Importer Window not set for Animation Editor '{name}'");
                return;
            }

            if (importedAnimatablesList == null)
            {
                FailSetup($"Imported Animatables List not set for Animation Editor '{name}'");
                return;
            }

            if (boneRootPrototype == null)
            {
                FailSetup($"Bone Root Prototype not set for Animation Editor '{name}'");
                return;
            }
            if (boneLeafPrototype == null)
            {
                FailSetup($"Bone Leaf Prototype not set for Animation Editor '{name}'");
                return;
            }
            if (keyframePrototype == null)
            {
                FailSetup($"Keyframe Prototype not set for Animation Editor '{name}'");
                return;
            }
            if (CurveEditor == null)
            {
                FailSetup($"Curve Editor not set for Animation Editor '{name}'");
                return;
            }
            
            if (curveEditor.OnStateChange == null) curveEditor.OnStateChange = new UnityEvent<AnimationCurveEditor.State, AnimationCurveEditor.State>();
            curveEditor.OnStateChange.AddListener((AnimationCurveEditor.State oldState, AnimationCurveEditor.State newState) =>
            {
                EditableAnimationCurve editedCurve = null;// curveEditor.Curve;
                if (curveEditor is SwoleCurveEditor sce)
                {
                    //bool setCurve = sce.EditableCurve == null;
                    //editedCurve = setCurve ? new EditableAnimationCurve(newState, sce.Curve) : sce.EditableCurve;
                    //if (setCurve) sce.SetCurve(editedCurve, false);
                    editedCurve = sce.EditableCurve;
                }
                else
                {
                    editedCurve = new EditableAnimationCurve(newState, curveEditor.Curve);
                }

                RecordRevertibleAction(new ChangeStateAction() 
                { 
                    
                    curveEditor = curveEditor, oldState = oldState, newState = newState,

                    onChange = (bool undo) =>
                    {
                        if (editedCurve != null) 
                        { 
                            StartEditingCurve(editedCurve, false, false);

                            IEnumerator Delayed()
                            {
                                yield return null;
                                RefreshCurveRenderer(true);
                                if (editMode == EditMode.BONE_CURVES || editMode == EditMode.PROPERTY_CURVES)
                                {
                                    RefreshKeyframes();
                                }
                            }

                            StartCoroutine(Delayed());
                        }
                    }
                
                });
                
                if (ReferenceEquals(lastEditedCurve, editedCurve))
                {
                    var activeSource = CurrentSource;
                    if (activeSource != null && activeSource.ContainsCurve(editedCurve))
                    {
                        activeSource.MarkAsDirty(); 
                    }
                }
                lastEditedCurve = editedCurve;

                IEnumerator Delayed()
                {
                    yield return null;
                    RefreshCurveRenderer(true);
                    if (editMode == EditMode.BONE_CURVES || editMode == EditMode.PROPERTY_CURVES)
                    {
                        RefreshKeyframes();
                    }
                }

                StartCoroutine(Delayed());

            }); 

            if (timelineWindow != null)
            {
                if (timelineWindow.OnSetScrubPosition == null) timelineWindow.OnSetScrubPosition = new UnityEvent<float>();
                timelineWindow.OnSetScrubPosition.AddListener(PlaySnapshotUnclamped);

                if (timelineWindow.OnResize == null) timelineWindow.OnResize = new UnityEvent();
                timelineWindow.OnResize.AddListener(OnSetTimelineSize);

                if (timelineWindow.OnSetLength == null) timelineWindow.OnSetLength = new UnityEvent<float>();
                timelineWindow.OnSetLength.AddListener(OnSetTimelineLength);
            }

            if (renderedBonesManager == null)
            {
                renderedBonesManager = new RenderedBonesManager(boneRootPrototype, boneLeafPrototype, null, null);
            }

            if (keyframePool == null) keyframePool = new GameObject("keyframePool").AddComponent<PrefabPool>();
            keyframePool.transform.SetParent(transform, false);
            keyframePool.Reinitialize(keyframePrototype, PoolGrowthMethod.Incremental, 1, 1, 1024);
            keyframePool.SetContainerTransform(KeyContainerTransform);

            if (loopButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(loopButton, ToggleLooping, true, true, false); 
                SetLooping(false, false);
            }
            if (timeCurveButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(timeCurveButton, ToggleUseTimeCurve, true, true, false);
                SetUseTimeCurve(true, false);  
            }
            if (recordButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(recordButton, ToggleRecording, true, true, false);
                SetRecording(false, false);
            }
            if (playButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(playButton, PlayDefault, true, true, false);
                pauseButton.SetActive(true);
            }
            if (pauseButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(pauseButton, Pause, true, true, false); 
                pauseButton.SetActive(false);
            }
            if (stopButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(stopButton, StopAndReset, true, true, false);
                stopButton.SetActive(false);
            }
            if (firstFrameButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(firstFrameButton, SkipToFirstFrame, true, true, false);
            }
            if (prevFrameButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(prevFrameButton, SkipToPreviousFrame, true, true, false);
            }
            if (nextFrameButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(nextFrameButton, SkipToNextFrame, true, true, false);
            }
            if (lastFrameButton != null)
            {
                CustomEditorUtils.SetButtonOnClickAction(lastFrameButton, SkipToFinalFrame, true, true, false);
            }

            if (string.IsNullOrEmpty(additiveEditorSetupScene))
            {
                string msg = "No additive editor setup scene was set. There will be no way to control the scene camera or to load and manipulate prefabs without it!";
                swole.LogWarning(msg);
                OnSetupFail?.Invoke();
                ShowSetupError(msg); 
            }
            else
            {

                try
                {

                    Camera mainCam = Camera.main;
                    EventSystem[] eventSystems = GameObject.FindObjectsByType<EventSystem>(FindObjectsSortMode.None);

                    SceneManager.LoadScene(additiveEditorSetupScene, LoadSceneMode.Additive);
                    var scn = SceneManager.GetSceneByName(additiveEditorSetupScene);
                    if (scn.IsValid())
                    {

                        bool hadExistingCamera = false;
                        Vector3 existingCameraPos = Vector3.zero;
                        Quaternion existingCameraRot = Quaternion.identity;
                        if (mainCam != null)
                        {
                            hadExistingCamera = true;
                            var camT = mainCam.transform;
                            existingCameraPos = camT.position;
                            existingCameraRot = camT.rotation;
                            Destroy(mainCam.gameObject); // Make room for new main camera in setup scene
                        }
                        foreach (var system in eventSystems) if (system != null) Destroy(system.gameObject); // Remove any existing event systems and use the one in the setup scene

                        IEnumerator FindRuntimeEditor()
                        {
                            while (!scn.isLoaded)
                            {
                                yield return null;
                                scn = SceneManager.GetSceneByBuildIndex(scn.buildIndex); 
                            }

                            if (runtimeEditor == null) runtimeEditor = GameObject.FindFirstObjectByType<RuntimeEditor>();
                            if (runtimeEditor == null)
                            {
                                FailSetup("No RuntimeEditor object was found! Objects cannot be edited without it. The additive editor setup scene should contain one.");
                            }
                            else
                            {
                                runtimeEditor.OnPreSelect += OnPreSelectCustomize;
                                runtimeEditor.OnSelectionChanged += OnSelectionChange;
                                runtimeEditor.OnBeginManipulateTransforms += BeginManipulationAction;
                                runtimeEditor.OnManipulateTransformsStep += ManipulationActionStep;
                                runtimeEditor.OnManipulateTransforms += RecordManipulationAction; 
                                
                                runtimeEditor.DisableGrid = true;
                                runtimeEditor.DisableUndoRedo = true;
                                runtimeEditor.DisableGroupSelect = true;
                                runtimeEditor.DisableSelectionBoundingBox = true;

#if BULKOUT_ENV
                                var rtSelect = RTObjectSelection.Get;
                                if (rtSelect != null)
                                {
                                    rtSelect.Settings.SetObjectLayerSelectable(boneOverlayLayer, true); // Make bone overlay layer selectable 
                                }
#endif
                                 
                                if (hadExistingCamera)
                                {
                                    mainCam = Camera.main;
                                    if (mainCam != null)
                                    {
                                        var camT = mainCam.transform;
                                        camT.SetPositionAndRotation(existingCameraPos, existingCameraRot);
                                    }
                                }

                                initialized = true;
                                OnSetupSuccess.Invoke();
                            }

                        }

                        StartCoroutine(FindRuntimeEditor()); // Wait for scene to fully load, then find the runtime editor.

                    }
                    else
                    {
                        ShowSetupError($"Invalid scene name '{additiveEditorSetupScene}'");
                    }

                }
                catch (Exception ex)
                {
                    ShowSetupError(ex.Message);
                    throw ex;
                } 

            }

            SetEditMode(editMode, false);
            SetPlaybackMode(PlaybackMode, false); 

            RenderingControl.SetRenderAnimationBones(true);

            if (undoButton != null) CustomEditorUtils.SetButtonOnClickAction(undoButton, Undo);
            if (redoButton != null) CustomEditorUtils.SetButtonOnClickAction(redoButton, Redo);
            undoSystem.OnChangeHistoryPosition += (int a, int b) => RefreshUndoButtons();
            RefreshUndoButtons();  
        }
        // Transient/modal windows that should never be tracked in session files.
        protected static readonly HashSet<string> untrackedWindows = new HashSet<string> { nameof(confirmationMessageWindow), nameof(animationEventEditWindow), nameof(saveSessionWindow), nameof(loadSessionWindow), nameof(boneSelectWindow) };

        protected List<(string name, RectTransform window)> trackedWindowFields;
        protected readonly ResizableWindowStateCollection windowStates = new ResizableWindowStateCollection();
        protected readonly ResizableWindowStateCollection defaultWindowStates = new ResizableWindowStateCollection();

        protected void GatherTrackedWindows()
        {
            if (trackedWindowFields != null) return;
            trackedWindowFields = new List<(string, RectTransform)>();
            var ids = new HashSet<string>();
            void AddWindow(string id, RectTransform window)
            {
                if (window == null || string.IsNullOrWhiteSpace(id) || untrackedWindows.Contains(id) || !ids.Add(id)) return;
                trackedWindowFields.Add((id, window));
            }

            foreach (var field in typeof(AnimationEditor).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (field.FieldType == typeof(RectTransform) && field.Name.EndsWith("Window")) AddWindow(field.Name, field.GetValue(this) as RectTransform);
            }


            // Any other window can opt in by having a UITrackedWindow component on its root
            foreach (var tag in FindObjectsOfType<UITrackedWindow>(true)) AddWindow(tag.ID, tag.GetComponent<RectTransform>());
        }

        /// <summary>
        /// Windows that fill themselves with data when opened. Restoring one as visible does not run its open logic, so it is run here.
        /// </summary>
        protected void RefreshRestoredWindows()
        {
            GatherTrackedWindows();
            foreach (var (name, window) in trackedWindowFields)
            {
                if (window == null || !window.gameObject.activeSelf) continue;

                if (name == nameof(boneGroupWindow)) OpenBoneGroupWindow();
                else if (name == nameof(ikGroupWindow)) OpenIKGroupWindow();
                else if (name == nameof(animationEventsWindow)) OpenAnimationEventsWindow();
                else if (name == nameof(audioSyncingWindow)) OpenAudioSyncingWindow();
            }
        }

        /// <summary>
        /// Open methods bring their window to the front, which scrambles the restored order. Re-applies the saved order afterwards.
        /// </summary>
        protected void ReapplyWindowOrder()
        {
            GatherTrackedWindows();
            UIWindowStateTracker.ApplyOrder(windowStates, trackedWindowFields);
        }

        protected void ApplyWindowStates(Session session)
        {
            GatherTrackedWindows();
            var sessionStates = new ResizableWindowStateCollection();
            if (session != null) sessionStates.SetAll(session.windowStates);

            UIWindowStateTracker.BeginRestore();
            try
            {
                foreach (var (fieldName, window) in trackedWindowFields)
                {
                    if (window == null) continue;

                    if (!sessionStates.TryGet(fieldName, out var state) && !defaultWindowStates.TryGet(fieldName, out state)) continue; // Windows missing from the session fall back to their defaults

                    state.ApplyWindowState(window);
                    windowStates.Set(fieldName, state);
                }

                UIWindowStateTracker.ApplyOrder(windowStates, trackedWindowFields);
            }
            finally { UIWindowStateTracker.EndRestore(); }

            foreach (var (fieldName, window) in trackedWindowFields)
            {
                if (window == null || !windowStates.TryGet(fieldName, out var state)) continue;

                var tag = window.GetComponent<UITrackedWindow>();
                if (tag != null) tag.NotifyStateLoaded(state.visible);
            }
        }

        /// <summary>
        /// Restores every
        /// </summary>
        public void ResetWindowsToDefault()
        {
            GatherTrackedWindows();
            UIWindowStateTracker.BeginRestore();
            try
            {
                foreach (var (fieldName, window) in trackedWindowFields)
                {
                    if (window == null || !defaultWindowStates.TryGet(fieldName, out var state)) continue;

                    state.ApplyWindowState(window);
                    windowStates.Set(fieldName, state);
                }
                UIWindowStateTracker.ApplyOrder(windowStates, trackedWindowFields);
            }
            finally { UIWindowStateTracker.EndRestore(); }
            SyncWindowStatesToSession();
        }

        protected void SyncWindowStatesToSession()
        {
            if (currentSession != null) currentSession.windowStates = windowStates.ToArray(); // Not marked dirty; the layout is saved along with the next save
        }

        protected void SetupWindowStateTracking()
        {
            GatherTrackedWindows();
            foreach (var (fieldName, window) in trackedWindowFields)
            {
                if (window == null) continue;

                defaultWindowStates.Set(fieldName, window.AsResizableWindowState()); // Captured before any session is loaded
            }
            UIWindowStateTracker.RecordOrder(defaultWindowStates, trackedWindowFields);
            foreach (var (fieldName, window) in trackedWindowFields)
            {
                if (window == null) continue;

                UIWindowStateTracker.Track(window, fieldName, windowStates, null, false, SyncWindowStatesToSession, () => this != null);
            }
        }

        protected virtual void Start()
        {
            PlaybackPosition = 0;

            SetupWindowStateTracking();

            RefreshRootObjects();

            ClearUndoHistory();
            undoSystem.maxHistorySize = 50;

            CursorProxy.UpdateRaycasterList();
        }

        protected void OnDestroy()
        {

            if (isPlaying) RenderingControl.SetRenderAnimationBones(true); 

            swole.Unregister(this); 

            if (currentSession != null) currentSession.Destroy();

            if (runtimeEditor != null)
            {
                runtimeEditor.OnPreSelect -= OnPreSelectCustomize;
                runtimeEditor = null;
            }

            if (renderedBonesManager != null)
            {
                renderedBonesManager.Dispose();
                renderedBonesManager = null;
            }
        }

        #region Keyframe Logic

        //public float KeyframeChunkSize => timelineWindow == null ? 0 : ((1f / timelineWindow.LengthInFrames) * timelineWindow.Length);

        protected static readonly List<ITransformCurve.Frame> _tempTransformFrames = new List<ITransformCurve.Frame>();
        protected static readonly List<IPropertyCurve.Frame> _tempPropertyFrames = new List<IPropertyCurve.Frame>();
        protected static readonly List<AnimationCurveEditor.KeyframeStateRaw> _tempKeyframes = new List<AnimationCurveEditor.KeyframeStateRaw>();
        protected static readonly List<EditableAnimationCurve> _tempCurves = new List<EditableAnimationCurve>();
        //protected static readonly List<CustomAnimation.Event> _tempEvents = new List<CustomAnimation.Event>();

        protected static readonly List<TransformCurve> _tempTransformCurves = new List<TransformCurve>();
        protected static readonly List<TransformLinearCurve> _tempTransformLinearCurves = new List<TransformLinearCurve>();  

        public delegate void EvaluateTransformLinearCurveKey(TransformLinearCurve curve, List<ITransformCurve.Frame> keyframesEdited);
        public delegate void EvaluatePropertyLinearCurveKey(PropertyLinearCurve curve, List<IPropertyCurve.Frame> keyframesEdited);
        public delegate void EvaluateAnimationCurveKey(EditableAnimationCurve curve, TimelinePositionToFrameIndex getFrameIndex, List<AnimationCurveEditor.KeyframeStateRaw> keyframesEdited);
        public delegate void EvaluateAnimationEvent(CustomAnimation.Event _event, TimelinePositionToFrameIndex getFrameIndex, List<CustomAnimation.Event> eventsEdited);

        public static void IterateTransformLinearCurves(ICollection<TransformLinearCurve> transformLinearCurves, EvaluateTransformLinearCurveKey evaluateKey, UndoableEditAnimationSourceData editRecord)
        {
            if (transformLinearCurves != null && evaluateKey != null)
            {
                foreach (var curve in transformLinearCurves)
                {
                    if (curve == null || curve.frames == null) continue;

                    editRecord?.SetOriginalRawTransformLinearCurveState(curve);
                    _tempTransformFrames.Clear();
                    _tempTransformFrames.AddRange(curve.frames);

                    evaluateKey.Invoke(curve, _tempTransformFrames);

                    _tempTransformFrames.Sort(AnimationUtils.CompareKey);
                    curve.frames = _tempTransformFrames.ToArray();
                    editRecord?.RecordRawTransformLinearCurveEdit(curve);
                }
                _tempTransformFrames.Clear();
            }
        }
        public static void IteratePropertyLinearCurves(ICollection<PropertyLinearCurve> propertyLinearCurves, EvaluatePropertyLinearCurveKey evaluateKey, UndoableEditAnimationSourceData editRecord)
        {
            if (propertyLinearCurves != null && evaluateKey != null)
            {
                foreach (var curve in propertyLinearCurves)
                {
                    if (curve == null || curve.frames == null) continue;

                    editRecord?.SetOriginalRawPropertyLinearCurveState(curve);
                    _tempPropertyFrames.Clear();
                    _tempPropertyFrames.AddRange(curve.frames);

                    evaluateKey.Invoke(curve, _tempPropertyFrames);

                    _tempPropertyFrames.Sort(AnimationUtils.CompareKey);
                    curve.frames = _tempPropertyFrames.ToArray();
                    editRecord?.RecordRawPropertyLinearCurveEdit(curve);
                }
                _tempPropertyFrames.Clear();
            }
        }
        public static void IterateTransformCurves(ICollection<TransformCurve> transformCurves, EvaluateAnimationCurveKey evaluateKey, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord)
        {
            if (transformCurves != null && evaluateKey != null)
            {
                foreach (var curve in transformCurves) 
                {
                    if (curve == null) continue;

                    editRecord?.SetOriginalRawTransformCurveState(curve);
                    _tempCurves.Clear();

                    _tempCurves.Add(curve.localPositionCurveX);
                    _tempCurves.Add(curve.localPositionCurveY);
                    _tempCurves.Add(curve.localPositionCurveZ);

                    _tempCurves.Add(curve.localRotationCurveX);
                    _tempCurves.Add(curve.localRotationCurveY);
                    _tempCurves.Add(curve.localRotationCurveZ);
                    _tempCurves.Add(curve.localRotationCurveW); 

                    _tempCurves.Add(curve.localScaleCurveX);
                    _tempCurves.Add(curve.localScaleCurveY);
                    _tempCurves.Add(curve.localScaleCurveZ);

                    IterateCurves(_tempCurves, evaluateKey, getFrameIndex, null);

                    _tempCurves.Clear();
                    editRecord?.RecordRawTransformCurveEdit(curve);
                }
            }
        }
        public static void IteratePropertyCurves(ICollection<PropertyCurve> propertyCurves, EvaluateAnimationCurveKey evaluateKey, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord)
        {
            if (propertyCurves != null && evaluateKey != null)
            {
                foreach (var curve in propertyCurves) 
                {
                    if (curve == null) continue;

                    editRecord?.SetOriginalRawPropertyCurveState(curve);
                    _tempCurves.Clear();

                    _tempCurves.Add(curve.propertyValueCurve);   

                    IterateCurves(_tempCurves, evaluateKey, getFrameIndex, null);  

                    _tempCurves.Clear();
                    editRecord?.RecordRawPropertyCurveEdit(curve);
                }
            }
        }
        public static void IterateCurves(ICollection<EditableAnimationCurve> curves, EvaluateAnimationCurveKey evaluateKey, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord)
        {
            if (curves != null && evaluateKey != null)
            {
                foreach (var curve in curves)
                {
                    if (curve == null || curve.length <= 0) continue;

                    editRecord?.SetOriginalRawCurveState(curve);
                    _tempKeyframes.Clear();
                    _tempKeyframes.AddRange(curve.Keys);

                    evaluateKey.Invoke(curve, getFrameIndex, _tempKeyframes);

                    _tempKeyframes.Sort(AnimationUtils.CompareKey);
                    curve.Keys = _tempKeyframes.ToArray();
                    editRecord?.RecordRawCurveEdit(curve);
                }
                _tempKeyframes.Clear();
            }
        }
        public static void IterateEvents(CustomAnimation animationEventSource, EvaluateAnimationEvent evaluateEvent, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord)
        {
            if (animationEventSource != null && evaluateEvent != null)
            {
                editRecord?.SetOriginalEvents(animationEventSource.events);
                _tempEvents.Clear();
                _tempEvents.AddRange(animationEventSource.events);
                foreach (var _event in animationEventSource.events)
                {
                    if (_event == null) continue;

                    editRecord?.SetOriginalEventState(_event);
                    evaluateEvent.Invoke(_event, getFrameIndex, _tempEvents);
                    editRecord?.RecordEventStateEdit(_event);
                }
                animationEventSource.events = _tempEvents.ToArray();
                _tempEvents.Clear();
                editRecord?.SetEditedEvents(animationEventSource.events);
            }
        }

        protected class TimelineKeyframe
        {
            public AnimationEditor editor;

            public int timelinePosition;

            protected bool selected;
            public bool IsSelected
            {
                get => selected;
                set
                {
                    if (value) Select(); else Deselect();
                }
            }
            public void Select() 
            { 
                selected = true;
                if (editor != null) Image.color = editor.selectedKeyColor;
            }
            public void Deselect()
            { 
                selected = false;
                if (editor != null) Image.color = editor.keyColor;
            }
            
            public GameObject instance;
            protected RectTransform rectTransform;
            public RectTransform RectTransform
            {
                get
                {
                    if (rectTransform == null) rectTransform = instance == null ? null : instance.GetComponent<RectTransform>();
                    return rectTransform;
                }
            }
            protected Image image;
            public Image Image
            {
                get
                {
                    if (image == null) image = instance == null ? null : instance.GetComponent<Image>();
                    return image;
                }
            }

            public List<TransformLinearCurve> transformLinearCurves;
            public List<PropertyLinearCurve> propertyLinearCurves;
            public List<EditableAnimationCurve> curves;
            public CustomAnimation animationEventSource;

            public void IterateTransformLinearCurves(EvaluateTransformLinearCurveKey evaluateKey, UndoableEditAnimationSourceData editRecord) => AnimationEditor.IterateTransformLinearCurves(transformLinearCurves, evaluateKey, editRecord);

            public void IteratePropertyLinearCurves(EvaluatePropertyLinearCurveKey evaluateKey, UndoableEditAnimationSourceData editRecord) => AnimationEditor.IteratePropertyLinearCurves(propertyLinearCurves, evaluateKey, editRecord);
            public void IterateCurves(EvaluateAnimationCurveKey evaluateKey, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord) => AnimationEditor.IterateCurves(curves, evaluateKey, getFrameIndex, editRecord);
            public void IterateEvents(EvaluateAnimationEvent evaluateEvent, TimelinePositionToFrameIndex getFrameIndex, UndoableEditAnimationSourceData editRecord) => AnimationEditor.IterateEvents(animationEventSource, evaluateEvent, getFrameIndex, editRecord);

            /// <summary>
            /// If moving multiple keys, the order of operation matters so that we avoid overlaps. Relocations should be ordered from lowest to highest timeline position or highest to lowest depending on the direction of the move.
            /// </summary>
            public void Relocate(UndoableEditAnimationSourceData editRecord, int newTimelinePosition, TimelinePositionToFrameIndex getFrameIndex, FrameIndexToTimelinePosition getTimelinePos)
            {
                if (transformLinearCurves != null)
                {
                    void Evaluate(TransformLinearCurve curve, List<ITransformCurve.Frame> keyframesEdited)
                    {
                        foreach (var frame in keyframesEdited) if (frame.timelinePosition == timelinePosition) frame.timelinePosition = newTimelinePosition;
                    }
                    IterateTransformLinearCurves(Evaluate, editRecord);
                }
                if (propertyLinearCurves != null)
                {
                    void Evaluate(PropertyLinearCurve curve, List<IPropertyCurve.Frame> keyframesEdited)
                    {
                        foreach (var frame in keyframesEdited) if (frame.timelinePosition == timelinePosition) frame.timelinePosition = newTimelinePosition;
                    }
                    IteratePropertyLinearCurves(Evaluate, editRecord);
                }

                float offset = (float)(getTimelinePos(newTimelinePosition) - getTimelinePos(timelinePosition));

                if (curves != null)
                {
                    void Evaluate(EditableAnimationCurve curve, TimelinePositionToFrameIndex getFrameIndex, List<AnimationCurveEditor.KeyframeStateRaw> keyframesEdited)
                    {
                        for (int a = 0; a < keyframesEdited.Count; a++)
                        {
                            var kf = keyframesEdited[a];
                            if (getFrameIndex((decimal)kf.time) == timelinePosition)
                            {
                                kf.time = kf.time + offset;
                                keyframesEdited[a] = kf;
                            }
                        }
                    }
                    IterateCurves(Evaluate, getFrameIndex, editRecord); 
                }
                if (animationEventSource != null)
                {
                    void Evaluate(CustomAnimation.Event _event, TimelinePositionToFrameIndex getFrameIndex, List<CustomAnimation.Event> eventsEdited)
                    {
                        if (getFrameIndex((decimal)_event.TimelinePosition) == timelinePosition)
                        {
                            _event.TimelinePosition = _event.TimelinePosition + offset; 
                        }
                    }
                    IterateEvents(Evaluate, getFrameIndex, editRecord);
                }

                timelinePosition = newTimelinePosition;
            }
            public void Delete(UndoableEditAnimationSourceData editRecord, TimelinePositionToFrameIndex getFrameIndex)
            {
                if (transformLinearCurves != null)
                {
                    void Evaluate(TransformLinearCurve curve, List<ITransformCurve.Frame> keyframesEdited)
                    {
                        keyframesEdited.RemoveAll(i => i.timelinePosition == timelinePosition);
                    }
                    IterateTransformLinearCurves(Evaluate, editRecord);
                }
                if (propertyLinearCurves != null)
                {
                    void Evaluate(PropertyLinearCurve curve, List<IPropertyCurve.Frame> keyframesEdited)
                    {
                        keyframesEdited.RemoveAll(i => i.timelinePosition == timelinePosition);
                    }
                    IteratePropertyLinearCurves(Evaluate, editRecord);
                }
                if (curves != null)
                {
                    void Evaluate(EditableAnimationCurve curve, TimelinePositionToFrameIndex getFrameIndex, List<AnimationCurveEditor.KeyframeStateRaw> keyframesEdited)
                    {
                        keyframesEdited.RemoveAll(i => getFrameIndex((decimal)i.time) == timelinePosition);
                    }
                    IterateCurves(Evaluate, getFrameIndex, editRecord);
                }
                if (animationEventSource != null)
                {
                    void Evaluate(CustomAnimation.Event _event, TimelinePositionToFrameIndex getFrameIndex, List<CustomAnimation.Event> eventsEdited)
                    {
                        if (_event == null) return;
                        eventsEdited.RemoveAll(i => getFrameIndex((decimal)_event.TimelinePosition) == timelinePosition);
                    }
                    IterateEvents(Evaluate, getFrameIndex, editRecord);
                }
            }
            public void CopyPaste(UndoableEditAnimationSourceData editRecord, TimelineKeyframe copy, float offset, TimelinePositionToFrameIndex getFrameIndex)
            {
                int frameOffset = copy.timelinePosition - timelinePosition;

                if (transformLinearCurves != null)
                {
                    if (copy.transformLinearCurves == null) copy.transformLinearCurves = new List<TransformLinearCurve>();
                    copy.transformLinearCurves.AddRange(transformLinearCurves);

                    void Evaluate(TransformLinearCurve curve, List<ITransformCurve.Frame> keyframesEdited)
                    {
                        foreach (var frame in curve.frames)
                        {
                            if (frame.timelinePosition != timelinePosition) continue;

                            var frameCopy = frame.Duplicate();
                            frameCopy.timelinePosition = frameCopy.timelinePosition + frameOffset;
                            keyframesEdited.Add(frameCopy); // Ordering doesn't matter because the list will be sorted
                        }
                    }
                    IterateTransformLinearCurves(Evaluate, editRecord);
                }
                if (propertyLinearCurves != null)
                {
                    if (copy.propertyLinearCurves == null) copy.propertyLinearCurves = new List<PropertyLinearCurve>();
                    copy.propertyLinearCurves.AddRange(propertyLinearCurves);

                    void Evaluate(PropertyLinearCurve curve, List<IPropertyCurve.Frame> keyframesEdited)
                    {
                        foreach (var frame in curve.frames)
                        {
                            if (frame.timelinePosition != timelinePosition) continue;

                            var frameCopy = frame.Duplicate();
                            frameCopy.timelinePosition = frameCopy.timelinePosition + frameOffset;
                            keyframesEdited.Add(frameCopy); // Ordering doesn't matter because the list will be sorted
                        }
                    }
                    IteratePropertyLinearCurves(Evaluate, editRecord);
                }
                if (curves != null)
                {
                    if (copy.curves == null) copy.curves = new List<EditableAnimationCurve>();
                    copy.curves.AddRange(curves);

                    void Evaluate(EditableAnimationCurve curve, TimelinePositionToFrameIndex getFrameIndex, List<AnimationCurveEditor.KeyframeStateRaw> keyframesEdited)
                    {
                        for (int a = 0; a < curve.length; a++)
                        {
                            var key = curve[a];
                            if (getFrameIndex((decimal)key.time) != timelinePosition) continue;

                            key.time = key.time + offset;
                            keyframesEdited.Add(key); // Ordering doesn't matter because the list will be sorted
                        }
                    }
                    IterateCurves(Evaluate, getFrameIndex, editRecord);
                }
                if (animationEventSource != null)
                {
                    if (copy.animationEventSource == null) copy.animationEventSource = animationEventSource;

                    void Evaluate(CustomAnimation.Event _event, TimelinePositionToFrameIndex getFrameIndex, List<CustomAnimation.Event> eventsEdited)
                    {
                        if (_event == null || getFrameIndex((decimal)_event.TimelinePosition) != timelinePosition) return;

                        var eventCopy = _event.Duplicate(false);
                        eventCopy.TimelinePosition = _event.TimelinePosition + offset; 
                        eventsEdited.Add(eventCopy);
                    }
                    IterateEvents(Evaluate, getFrameIndex, editRecord);
                }
            }
        }
        protected readonly Dictionary<int, TimelineKeyframe> keyframeInstances = new Dictionary<int, TimelineKeyframe>();
        protected void ClearKeyframes()
        {
            ClearClipboard();
            foreach (var pair in keyframeInstances)
            {
                var key = pair.Value;
                if (key == null) continue;
                if (key.instance != null)
                {
                    keyframePool.Release(key.instance);
                    key.instance.SetActive(false);
                }

                key.transformLinearCurves?.Clear();
                key.propertyLinearCurves?.Clear();
                key.curves?.Clear();

                key.editor = null;
                key.instance = null;
                key.transformLinearCurves = null;
                key.propertyLinearCurves = null;
                key.curves = null;
                key.animationEventSource = null;  
            }
            keyframeInstances.Clear();
        }
        protected void RefreshKeyframePosition(TimelineKeyframe key)
        {
            if (timelineWindow == null) return;

            var timelineTransform = timelineWindow.ContainerTransform;
            RefreshKeyframePosition(key, timelineTransform); 
        }
        protected void RefreshKeyframePosition(TimelineKeyframe key, RectTransform timelineTransform)
        {
            if (key.instance == null) return;
            var rT = key.RectTransform;
            rT.SetParent(timelineTransform);
            rT.anchorMin = rT.anchorMax = new Vector2(timelineWindow.GetVisibleTimelineNormalizedFramePosition(key.timelinePosition), keyframeAnchorY);
            rT.anchoredPosition3D = Vector3.zero;
        }
        public void RefreshKeyframePositions()
        {
            if (timelineWindow == null)
            {
                ClearKeyframes();
                return;
            }

            var timelineTransform = KeyContainerTransform;
            foreach (var element in keyframeInstances) RefreshKeyframePosition(element.Value, timelineTransform);
        }

        private int keyRelocationOffset;
        private int lastDragFrame;
        private static readonly List<TimelineKeyframe> tempKeys = new List<TimelineKeyframe>();
        public bool RelocateSelectedkeyframes(int offset)
        {
            if (offset == 0) return true;
            tempKeys.Clear();
            foreach (var pair in keyframeInstances) 
            {
                if (pair.Value.IsSelected) tempKeys.Add(pair.Value);       
            }

            foreach (var key in tempKeys) 
            {
                int newFrame = key.timelinePosition + offset; 
                if (newFrame < 0 || newFrame >= timelineWindow.LengthInFrames) return false; // Cancel due to key out of range
                if (keyframeInstances.TryGetValue(newFrame, out TimelineKeyframe existingKey) && !existingKey.IsSelected) return false; // Cancel due to overlapping key
            } 

            if (tempKeys.Count > 0)
            {
                var activeSource = CurrentSource;
                if (activeSource == null) return false;

                activeSource.MarkAsDirty();
            } 
            else return true;

            var editRecord = BeginNewAnimationEditRecord();

            var timelineTransform = KeyContainerTransform;
            foreach (var key in tempKeys) keyframeInstances.Remove(key.timelinePosition);

            tempKeys.Sort(CompareKey); // Sort by timeline position
            if (offset < 0) // order of operation matters to avoid creating overlaps that would move keys multiple times
            {
                for (int i = 0; i < tempKeys.Count; i++) 
                {
                    var key = tempKeys[i]; 
                    int newTimelinePosition = key.timelinePosition + offset; 
                    key.Relocate(editRecord, newTimelinePosition, timelineWindow.CalculateFrameAtTimelinePosition, timelineWindow.FrameToTimelinePosition);
                    keyframeInstances[newTimelinePosition] = key;
                    RefreshKeyframePosition(key, timelineTransform);
                }
            } 
            else
            {
                for (int i = (tempKeys.Count - 1); i >= 0; i--) 
                {
                    var key = tempKeys[i];
                    int newTimelinePosition = key.timelinePosition + offset;
                    key.Relocate(editRecord, newTimelinePosition, timelineWindow.CalculateFrameAtTimelinePosition, timelineWindow.FrameToTimelinePosition);
                    keyframeInstances[newTimelinePosition] = key;
                    RefreshKeyframePosition(key, timelineTransform);
                }
            }
            
            tempKeys.Clear();

            CommitAnimationEditRecord();
            
            RedrawAllCurves();
            if (editMode == EditMode.ANIMATION_EVENTS) RefreshAnimationEventsWindow();

            return true;
        }
        public int SelectedKeyframeCount
        {
            get
            {
                int count = 0;
                foreach (var pair in keyframeInstances) if (pair.Value.IsSelected) count++;
                return count;
            }
        }
        public void DeselectAllKeyframes()
        {
            foreach (var pair in keyframeInstances) pair.Value.Deselect();
        }
        public void SelectAllKeyframes()
        {
            foreach (var pair in keyframeInstances) pair.Value.Select(); 
        }
        public void DeleteSelectedKeyframes()
        {
            var editRecord = BeginNewAnimationEditRecord();

            bool flag = false;
            foreach (var pair in keyframeInstances) if (pair.Value.IsSelected) 
                { 
                    pair.Value.Delete(editRecord, timelineWindow.CalculateFrameAtTimelinePosition);
                    flag = true;
                }

            if (flag)
            {
                RefreshKeyframes();
                RedrawAllCurves();

                var source = CurrentSource;
                if (source != null) source.MarkAsDirty();

                CommitAnimationEditRecord();
            } 
            else
            {
                DiscardAnimationEditRecord();
            }
        }
        protected int copyFromFrameIndex = -1;
        protected readonly List<int> keysToCopy = new List<int>();
        public void ClearClipboard()
        {
            copyFromFrameIndex = -1;
            keysToCopy.Clear();
        }
        public void CopyKeyframes()
        {
            ClearClipboard();

            foreach (var pair in keyframeInstances)
            {
                var key = pair.Value;
                if (key == null || !key.IsSelected) continue; 

                keysToCopy.Add(pair.Key);
            }

            if (keysToCopy.Count > 0) copyFromFrameIndex = timelineWindow == null ? keyframeInstances[keysToCopy[0]].timelinePosition : timelineWindow.ScrubFrame; 
        }
        public void PasteKeyframes(int pasteToFrameIndex) 
        {
            if (timelineWindow == null || copyFromFrameIndex < 0 || pasteToFrameIndex == copyFromFrameIndex || pasteToFrameIndex < 0) return;

            int frameOffset = pasteToFrameIndex - copyFromFrameIndex;
            float offset = (float)(timelineWindow.FrameToTimelinePosition(pasteToFrameIndex) - timelineWindow.FrameToTimelinePosition(copyFromFrameIndex));

            tempKeys.Clear();
            foreach(var frameIndex in keysToCopy) 
            {
                if (!keyframeInstances.TryGetValue(frameIndex, out var key)) continue;
                tempKeys.Add(key); 
            }

            if (tempKeys.Count > 0)
            {
                var activeSource = CurrentSource;
                if (activeSource == null) return;

                activeSource.MarkAsDirty(); 
            }

            var editRecord = BeginNewAnimationEditRecord();

            foreach (var toCopy in tempKeys)
            {
                var copy = GetOrCreateKeyframe(toCopy.timelinePosition + frameOffset);
                if (copy == null) continue;

                toCopy.CopyPaste(editRecord, copy, offset, timelineWindow.CalculateFrameAtTimelinePosition);  
            }
            tempKeys.Clear();

            RefreshKeyframePositions();

            CommitAnimationEditRecord();
        }
        private int lastClickedKey = -1;
        protected TimelineKeyframe GetOrCreateKeyframe(int timelinePosition)
        {
            if (keyframeInstances.TryGetValue(timelinePosition, out TimelineKeyframe key)) return key;

            if (timelinePosition > timelineWindow.LengthInFrames || !keyframePool.TryGetNewInstance(out GameObject keyObj)) return null;

            keyObj.SetActive(true);

            key = new TimelineKeyframe();
            key.editor = this;
            keyframeInstances[timelinePosition] = key;
            key.timelinePosition = timelinePosition;
            key.instance = keyObj;
            key.Deselect();

            var draggable = keyObj.AddOrGetComponent<UIDraggable>();
            draggable.freeze = true;
            draggable.navigation = default;
            if (draggable.OnClick == null) draggable.OnClick = new UnityEvent(); else draggable.OnClick.RemoveAllListeners();
            draggable.OnClick.AddListener(() =>
            {
                if (InputProxy.Modding_ModifyActionKey)
                {
                    if (lastClickedKey >= 0)
                    {
                        int min = Mathf.Min(lastClickedKey, timelinePosition);
                        int max = Mathf.Max(lastClickedKey, timelinePosition);
                        foreach (var key_ in keyframeInstances)
                        {
                            if (key_.Key < max && key_.Key > min && key_.Value != null) key_.Value.Select();
                        }
                    }
                    key.Select();
                    lastClickedKey = timelinePosition;
                }
                else if (InputProxy.Modding_PrimeActionKey)
                {
                    key.IsSelected = !key.IsSelected;
                    if (key.IsSelected)
                    {
                        lastClickedKey = timelinePosition;
                    } 
                    else
                    {
                        lastClickedKey = -1;
                    }
                }
                else
                {
                    foreach (var pair in keyframeInstances) pair.Value.Deselect(); // Deselect all other keys
                    key.Select();
                    lastClickedKey = timelinePosition;
                }
            });
            VarRef<bool> newlySelectedFlag = new VarRef<bool>(false);
            if (draggable.OnDragStart == null) draggable.OnDragStart = new UnityEvent(); else draggable.OnDragStart.RemoveAllListeners();
            draggable.OnDragStart.AddListener(() =>
            {
                draggable.cancelNextClick = true;
                newlySelectedFlag.value = !key.IsSelected;
                key.Select();
            });
            if (draggable.OnDragStop == null) draggable.OnDragStop = new UnityEvent(); else draggable.OnDragStop.RemoveAllListeners();
            draggable.OnDragStop.AddListener(() =>
            {
                if (newlySelectedFlag) key.Deselect();
            });
            if (draggable.OnDragStep == null) draggable.OnDragStep = new UnityEvent(); else draggable.OnDragStep.RemoveAllListeners();
            if (timelineWindow != null)
            {
                draggable.OnDragStep.AddListener(() =>
                {
                    lastDragFrame = Time.frameCount; 
                    var canvas = timelineWindow.Canvas;
                    Vector3 cursorPos = timelineWindow.ContainerTransform.InverseTransformPoint(canvas.transform.TransformPoint(AnimationCurveEditorUtils.ScreenToCanvasPosition(canvas, CursorProxy.ScreenPosition)));
                    float posInContainer = timelineWindow.GetNormalizedPositionFromLocalPosition(cursorPos);

                    int newFrame = timelineWindow.CalculateFrameAtTimelinePosition((decimal)timelineWindow.GetTimeFromNormalizedPosition(posInContainer, true));
                    if (newFrame != key.timelinePosition) 
                    {
                        //RelocateSelectedkeyframes(newFrame - key.timelinePosition);
                        keyRelocationOffset = newFrame - key.timelinePosition;
                    }
                });
            }

            return key;
        }
        public void RefreshKeyframes()
        {
            ClearKeyframes();

            var animatable = ActiveAnimatable;
            if (animatable == null) return;
            var activeSource = animatable.CurrentSource;
            if (activeSource == null || activeSource.rawAnimation == null) return;

            void TryAddCurve(EditableAnimationCurve curve)
            {
                if (curve == null || curve.length <= 0) return;

                for(int a = 0; a < curve.length; a++)
                {
                    var keyframe = curve[a];
                    //var key = GetOrCreateKeyframe(Mathf.FloorToInt(keyframe.time * activeSource.rawAnimation.framesPerSecond));
                    var key = GetOrCreateKeyframe(timelineWindow.CalculateFrameAtTimelinePosition((decimal)keyframe.time));
                    if (key != null) 
                    {
                        if (key.curves == null) key.curves = new List<EditableAnimationCurve>();
                        key.curves.Add(curve); 
                    }
                }
            }
            void TryAddTransformLinearCurve(TransformLinearCurve curve)
            {
                if (curve == null || curve.FrameLength <= 0) return;

                foreach(var frame in curve.frames)
                {
                    var key = GetOrCreateKeyframe(frame.timelinePosition);
                    if (key != null)
                    {
                        if (key.transformLinearCurves == null) key.transformLinearCurves = new List<TransformLinearCurve>(); 
                        key.transformLinearCurves.Add(curve);
                    }
                }
            }
            void TryAddPropertyLinearCurve(PropertyLinearCurve curve)
            {
                if (curve == null || curve.FrameLength <= 0) return;

                foreach (var frame in curve.frames)
                {
                    var key = GetOrCreateKeyframe(frame.timelinePosition);
                    if (key != null)
                    {
                        if (key.propertyLinearCurves == null) key.propertyLinearCurves = new List<PropertyLinearCurve>();
                        key.propertyLinearCurves.Add(curve);
                    }
                }
            }
            void TrySetAnimationEventSource(CustomAnimation eventSource)
            {
                if (eventSource == null || eventSource.events == null) return;

                foreach(var _event in eventSource.events)
                {
                    if (_event == null) continue;

                    var key = GetOrCreateKeyframe(timelineWindow.CalculateFrameAtTimelinePosition((decimal)_event.TimelinePosition));
                    if (key != null)
                    {
                        key.animationEventSource = eventSource;
                    }
                }
            }

            switch (editMode)
            {
                case EditMode.ALL_KEYS:
                case EditMode.ALL_BONE_KEYS:
                case EditMode.ALL_PROPERTY_KEYS:
                    if ((editMode == EditMode.ALL_KEYS || editMode == EditMode.ALL_BONE_KEYS) && activeSource.rawAnimation.transformAnimationCurves != null)
                    {
                        foreach (var curveInfo in activeSource.rawAnimation.transformAnimationCurves)
                        {
                            if (curveInfo.infoMain.isLinear)
                            {
                                if (activeSource.rawAnimation.transformLinearCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.transformLinearCurves.Length) continue;
                                var curve = activeSource.rawAnimation.transformLinearCurves[curveInfo.infoMain.curveIndex];
                                if (curve == null) continue;

                                TryAddTransformLinearCurve(curve);
                            } 
                            else
                            {
                                if (activeSource.rawAnimation.transformCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.transformCurves.Length) continue;
                                var curve = activeSource.rawAnimation.transformCurves[curveInfo.infoMain.curveIndex];
                                if (curve == null) continue;

                                TryAddCurve(curve.localPositionCurveX);
                                TryAddCurve(curve.localPositionCurveY);
                                TryAddCurve(curve.localPositionCurveZ);

                                TryAddCurve(curve.localRotationCurveX);
                                TryAddCurve(curve.localRotationCurveY);
                                TryAddCurve(curve.localRotationCurveZ);
                                TryAddCurve(curve.localRotationCurveW);

                                TryAddCurve(curve.localScaleCurveX);
                                TryAddCurve(curve.localScaleCurveY);
                                TryAddCurve(curve.localScaleCurveZ);
                            }
                        }
                    }

                    if ((editMode == EditMode.ALL_KEYS || editMode == EditMode.ALL_PROPERTY_KEYS) && activeSource.rawAnimation.propertyAnimationCurves != null)
                    {
                        foreach (var curveInfo in activeSource.rawAnimation.propertyAnimationCurves)
                        {
                            if (curveInfo.infoMain.isLinear)
                            {
                                if (activeSource.rawAnimation.propertyLinearCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.propertyLinearCurves.Length) continue;
                                var curve = activeSource.rawAnimation.propertyLinearCurves[curveInfo.infoMain.curveIndex];
                                if (curve == null) continue;

                                TryAddPropertyLinearCurve(curve);
                            }
                            else
                            {
                                if (activeSource.rawAnimation.propertyCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.propertyCurves.Length) continue;
                                var curve = activeSource.rawAnimation.propertyCurves[curveInfo.infoMain.curveIndex];
                                if (curve == null) continue;

                                TryAddCurve(curve.propertyValueCurve); 
                            }
                        }
                    }
                    break;

                case EditMode.SELECTED_BONE_KEYS:
                case EditMode.BONE_KEYS:
                    if (activeSource.rawAnimation.transformAnimationCurves != null)
                    {

                        void AddBoneKeys(PoseableBone bone)
                        {
                            if (bone != null && bone.transform != null)
                            {
                                string boneName = bone.name.AsID();
                                foreach (var curveInfo in activeSource.rawAnimation.transformAnimationCurves)
                                {
                                    if (curveInfo.infoMain.isLinear)
                                    {
                                        if (activeSource.rawAnimation.transformLinearCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.transformLinearCurves.Length) continue;
                                        var curve = activeSource.rawAnimation.transformLinearCurves[curveInfo.infoMain.curveIndex];
                                        if (curve == null || curve.frames == null || curve.TransformName.AsID() != boneName) continue;

                                        TryAddTransformLinearCurve(curve);
                                    }
                                    else
                                    {
                                        if (activeSource.rawAnimation.transformCurves == null || curveInfo.infoMain.curveIndex < 0 || curveInfo.infoMain.curveIndex >= activeSource.rawAnimation.transformCurves.Length) continue;
                                        var curve = activeSource.rawAnimation.transformCurves[curveInfo.infoMain.curveIndex];
                                        if (curve == null || curve.TransformName.AsID() != boneName) continue;

                                        if (selectedBoneKeyGroupUI == BoneKeyGroup.All || selectedBoneKeyGroupUI == BoneKeyGroup.LocalPosition)
                                        {
                                            TryAddCurve(curve.localPositionCurveX);
                                            TryAddCurve(curve.localPositionCurveY);
                                            TryAddCurve(curve.localPositionCurveZ);
                                        }
                                        if (selectedBoneKeyGroupUI == BoneKeyGroup.All || selectedBoneKeyGroupUI == BoneKeyGroup.LocalRotation)
                                        {
                                            TryAddCurve(curve.localRotationCurveX);
                                            TryAddCurve(curve.localRotationCurveY);
                                            TryAddCurve(curve.localRotationCurveZ);
                                            TryAddCurve(curve.localRotationCurveW);
                                        }
                                        if (selectedBoneKeyGroupUI == BoneKeyGroup.All || selectedBoneKeyGroupUI == BoneKeyGroup.LocalScale)
                                        {
                                            TryAddCurve(curve.localScaleCurveX);
                                            TryAddCurve(curve.localScaleCurveY);
                                            TryAddCurve(curve.localScaleCurveZ);
                                        }
                                    }
                                }
                            }
                        }

                        if (editMode == EditMode.BONE_KEYS)
                        {
                            if (selectedBoneUI >= 0 && selectedBoneUI < renderedBonesManager.poseableBones.Count) AddBoneKeys(renderedBonesManager.poseableBones[selectedBoneUI]);
                        } 
                        else if (editMode == EditMode.SELECTED_BONE_KEYS)
                        {
                            _tempPoseableBones.Clear();
                            GetSelectedPoseableBones(null, _tempPoseableBones);

                            foreach(var bone in _tempPoseableBones) AddBoneKeys(bone);                           
                        }

                    }
                    break;

                case EditMode.BONE_CURVES:
                    if (selectedBoneUI >= 0 && selectedBoneUI < renderedBonesManager.poseableBones.Count)
                    {
                        var bone = renderedBonesManager.poseableBones[selectedBoneUI];
                        if (bone != null && bone.transform != null)
                        {
                            activeSource.rawAnimation.TryGetTransformCurves(bone.name, out _, out _, out ITransformCurve mainCurve, out _);
                            if (mainCurve != null)
                            {
                                if (mainCurve is TransformLinearCurve linearCurve)
                                {
                                    TryAddTransformLinearCurve(linearCurve);
                                }
                                else if (mainCurve is TransformCurve curve)
                                {
                                    switch(selectedTransformPropertyUI)
                                    {
                                        case TransformProperty.localPosition_x:
                                            TryAddCurve(curve.localPositionCurveX);
                                            break;
                                        case TransformProperty.localPosition_y:
                                            TryAddCurve(curve.localPositionCurveY);
                                            break;
                                        case TransformProperty.localPosition_z:
                                            TryAddCurve(curve.localPositionCurveZ);
                                            break;

                                        case TransformProperty.localRotation_x:
                                            TryAddCurve(curve.localRotationCurveX);
                                            break;
                                        case TransformProperty.localRotation_y:
                                            TryAddCurve(curve.localRotationCurveY);
                                            break;
                                        case TransformProperty.localRotation_z:
                                            TryAddCurve(curve.localRotationCurveZ);
                                            break;
                                        case TransformProperty.localRotation_w:
                                            TryAddCurve(curve.localRotationCurveW);
                                            break;

                                        case TransformProperty.localScale_x:
                                            TryAddCurve(curve.localScaleCurveX);
                                            break;
                                        case TransformProperty.localScale_y:
                                            TryAddCurve(curve.localScaleCurveY);
                                            break;
                                        case TransformProperty.localScale_z:
                                            TryAddCurve(curve.localScaleCurveZ);
                                            break;
                                    }
                                }
                            }
                        }
                    }
                    break;

                case EditMode.PROPERTY_CURVES:
                    if (!string.IsNullOrWhiteSpace(selectedPropertyId))
                    {
                        activeSource.rawAnimation.TryGetPropertyCurves(selectedPropertyId, out _, out _, out IPropertyCurve mainCurve, out _);
                        if (mainCurve != null)
                        {
                            if (mainCurve is PropertyLinearCurve linearCurve)
                            {
                                TryAddPropertyLinearCurve(linearCurve);
                            }
                            else if (mainCurve is PropertyCurve curve)
                            {
                                TryAddCurve(curve.propertyValueCurve);
                            }
                        }
                    }
                    break;

                case EditMode.ANIMATION_EVENTS:
                    TrySetAnimationEventSource(activeSource.rawAnimation);
                    break;
            }

            RefreshKeyframePositions();

            if (animationEventsWindow != null && animationEventsWindow.gameObject.activeInHierarchy)
            {
                RefreshAnimationEventsWindow(); 
            }
        }

        #endregion

        //private List<AnimatableAsset> animatablesCache = new List<AnimatableAsset>();
        private List<ResourceItem> animatablesCache = new List<ResourceItem>();
        public void OpenAnimatableImporter()
        {
            if (animatableImporterWindow == null) return;

            UIPopup popup = animatableImporterWindow.GetComponentInChildren<UIPopup>(true);

            UICategorizedList list = animatableImporterWindow.GetComponentInChildren<UICategorizedList>(true);
            if (list != null) 
            {
                list.Clear(false); 

                animatablesCache.Clear();
                //animatablesCache = AnimationLibrary.GetAllAnimatablesAsList(animatablesCache);
                animatablesCache.AddRange(ResourceDB.GetAllShallowAssets<AnimatableAsset>());

                foreach (var animatable in animatablesCache)
                {
                    list.AddNewListMember(/*animatable.name*/animatable.GetMetaData(nameof(AnimatableAsset.name)), /*animatable.type*/animatable.GetMetaData(nameof(AnimatableAsset.type)).ToString().ToUpper(), () => {
                        
                        if (popup != null) popup.Close();
                        ImportNewAnimatable(/*animatable*/animatable.Load<AnimatableAsset>(), true, true);
                    
                    }, GetRigIcon(/*animatable.type*/animatable.GetMetaData(nameof(AnimatableAsset.type))));  
                }
            } 

            animatableImporterWindow.gameObject.SetActive(true);
            animatableImporterWindow.SetAsLastSibling();
            if (popup != null) popup.Elevate();
        }

        public static void DisableAllProceduralAnimationComponents(GameObject gameObject) => SetActiveStateOfAllProceduralAnimationComponents(gameObject, false);
        public static void EnableAllProceduralAnimationComponents(GameObject gameObject) => SetActiveStateOfAllProceduralAnimationComponents(gameObject, true);
        public static void SetActiveStateOfAllProceduralAnimationComponents(GameObject gameObject, bool active)
        {
            var components = gameObject.GetComponentsInChildren<MonoBehaviour>();
            foreach (var component in components)
            {
                if (component == null) continue;

                if (component is IProcedurallyAnimated procedural)
                {
                    procedural.ApplyAnimationEditorState(active); // Centralized rules; 'active' here means the editor is playing back
                    continue;
                }

                var type = component.GetType();
                while (type != null)
                {
                    if (type.Name.IndexOf("Cloth") >= 0)
                    {
                        component.enabled = active;
                        break;
                    }
                    if (type.Name.IndexOf("DynamicBone") >= 0)
                    {
                        component.enabled = active;  
                        break;
                    }

                    type = type.BaseType;
                }
            }

            var rigidbodies = gameObject.GetComponentsInChildren<Rigidbody>();
            foreach(var rb in rigidbodies) rb.isKinematic = !active; 
        }

        public static void DisableEditorBreakingComponents(GameObject gameObject)
        {
            if (gameObject == null) return;

            var lockManager = gameObject.GetComponentInChildren<TransformLockManager>(true); 
            if (lockManager != null) lockManager.enabled = false;
        }

        public static void AddAnimatableToScene(AnimatableAsset animatable, out GameObject instance, out CustomAnimator animator, bool overrideUpdateCalls = true)
        {
            instance = null;
            animator = null;

            if (animatable == null) return;

            instance = GameObject.Instantiate(animatable.Prefab);
            DisableAllProceduralAnimationComponents(instance);
            DisableEditorBreakingComponents(instance);

            Transform transform = instance.transform;
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            animator = instance.GetComponentInChildren<CustomAnimator>();
            if (animator != null)
            {
                animator.OverrideUpdateCalls = overrideUpdateCalls;
                animator.disableMultithreading = false;
                animator.enabled = false;

                animator.EnsureInitialization();
            }

             
        }

        public static ImportedAnimatable AddAnimatableToScene(AnimatableAsset animatable, int copy=0, bool overrideUpdateCalls = true)
        {
            if (animatable == null) return null; 

            ImportedAnimatable obj = new ImportedAnimatable() { id = animatable.name, displayName = animatable.name + (copy <= 0 ? "" : $" ({copy})"), index = -1 };

            obj.Initialize(animatable);
            if (obj.animator != null)
            {
                if (obj.animator.OverrideUpdateCalls != overrideUpdateCalls) obj.animator.OverrideUpdateCalls = overrideUpdateCalls;
            } 

            return obj;
        }

        public const string previewPrefix = "preview";
        public const string previewLayer_Main = "main";

        public const string restPosePrefix = "restPose";
        public const string restPoseLayer_Main = "main";

        [Serializable]
        public class Session : SwoleObject<Session, Session.Serialized>
        {

            [NonSerialized]
            protected bool isDirty;
            public bool IsDirty
            {
                get => isDirty;
                set => isDirty = value;
            }

            #region Serialization

            public override Serialized AsSerializableStruct() => this;
            public override string AsJSON(bool prettyPrint = false) => AsSerializableStruct().AsJSON(prettyPrint);

            [Serializable]
            public struct Serialized : ISerializableContainer<Session, Session.Serialized>
            {

                public string name;
                public string SerializedName => name;

                public int playbackMode;

                public MiscSettings miscSettings;
                public CameraSettings cameraSettings;

                public int activeObjectIndex;
                public MirroringMode mirroringMode;
                public ImportedAnimatable.Serialized[] importedObjects;

                public ResizableWindowState[] windowStates;

                public Session AsOriginalType(PackageInfo packageInfo = default) => new Session(this, packageInfo);

                public object AsNonserializableObject(PackageInfo packageInfo = default) => AsOriginalType(packageInfo);

                public string AsJSON(bool prettyPrint = false) => swole.Engine.ToJson(this, prettyPrint);
                public static Serialized FromJSON(string json) => swole.FromJson<Serialized>(json);
            }

            public static implicit operator Serialized(Session source)
            {
                Serialized s = new Serialized();

                s.name = source.name;
                s.playbackMode = (int)source.playbackMode;
                s.miscSettings = source.miscSettings;
                s.cameraSettings = source.cameraSettings;
                s.activeObjectIndex = source.activeObjectIndex;
                s.mirroringMode = source.mirroringMode;
                s.windowStates = source.windowStates;

                if (source.importedObjects != null)
                {
                    s.importedObjects = new ImportedAnimatable.Serialized[source.importedObjects.Count];
                    for (int a = 0; a < source.importedObjects.Count; a++) s.importedObjects[a] = source.importedObjects[a];
                }
                return s;
            }

            public Session(Session.Serialized serializable, PackageInfo packageInfo = default) : base(serializable)
            {
                this.name = serializable.name;
                this.playbackMode = (PlayMode)serializable.playbackMode;
                this.miscSettings = serializable.miscSettings;
                this.cameraSettings = serializable.cameraSettings;
                this.activeObjectIndex = serializable.activeObjectIndex;
                this.mirroringMode = serializable.mirroringMode;
                this.windowStates = serializable.windowStates;

                if (serializable.importedObjects != null)
                {
                    if (this.importedObjects == null) this.importedObjects = new List<ImportedAnimatable>();
                    this.importedObjects.Clear();

                    for (int a = 0; a < serializable.importedObjects.Length; a++) this.importedObjects.Add(serializable.importedObjects[a].AsOriginalType(packageInfo)); 
                }
            }

            #endregion

            public string name;
            public override string SerializedName => name;

            public Session(string name) : base(default)
            {
                this.name = name;
            }

            public void Destroy()
            {
                if (importedObjects != null)
                {
                    foreach (var obj in importedObjects) if (obj != null) obj.Destroy();
                    importedObjects = null;
                }
            }

            public PlayMode playbackMode;

            public ResizableWindowState[] windowStates;

            [Serializable]
            public struct MiscSettings
            {

                public static MiscSettings Default => new MiscSettings() { hideFloor = false };

                public bool hideFloor; 

                public override bool Equals(object obj)
                {
                    if (obj is MiscSettings settings) return this == settings;
                    return base.Equals(obj);
                }

                public override int GetHashCode() => base.GetHashCode();

                public static bool operator ==(MiscSettings settA, MiscSettings settB)
                {
                    if (settA.hideFloor != settB.hideFloor) return false;

                    return true;
                }
                public static bool operator !=(MiscSettings settA, MiscSettings settB) => !(settA == settB); 
            }
            protected MiscSettings miscSettings;
            public MiscSettings Settings
            {
                get => miscSettings;
                set
                {
                    if (miscSettings != value)
                    {
                        miscSettings = value;
                        IsDirty = true;
                    }
                }
            }

            protected CameraSettings cameraSettings;
            public CameraSettings CameraSettings
            {
                get => cameraSettings;
                set
                {
                    if (cameraSettings != value)
                    {
                        cameraSettings = value;
                        IsDirty = true;
                    }
                }
            }

            public int activeObjectIndex=-1;
            public List<ImportedAnimatable> importedObjects = new List<ImportedAnimatable>();
            public ImportedAnimatable GetAnimatable(int index)
            {
                if (index < 0 || importedObjects == null || index >= importedObjects.Count) return null;
                return importedObjects[index];
            }

            public ImportedAnimatable ActiveObject
            {
                get
                {
                    if (importedObjects == null || activeObjectIndex < 0 || activeObjectIndex >= importedObjects.Count) return null;
                    return importedObjects[activeObjectIndex];
                }
            }

            public void SetVisibilityOfObject(AnimationEditor editor, int index, bool visible, bool locked, bool undoable)
            {
                if (importedObjects == null || index < 0 || index >= importedObjects.Count) return;
                SetVisibilityOfObject(editor, importedObjects[index], visible, locked, undoable);
            }
            public void SetVisibilityOfObject(AnimationEditor editor, ImportedAnimatable obj, bool visible, bool locked, bool undoable)
            {
                if (obj == null) return;
                obj.SetVisibility(editor, visible, locked, undoable);
            }
            public void SetVisibilityOfSource(AnimationEditor editor, int animatableIndex, int sourceIndex, bool visible, bool locked, bool undoable)
            {
                if (importedObjects == null || animatableIndex < 0 || animatableIndex >= importedObjects.Count) return;

                var obj = importedObjects[animatableIndex];
                if (obj == null) return;

                SetVisibilityOfSource(editor, obj, sourceIndex, visible, locked, undoable);
            }
            public void SetVisibilityOfSource(AnimationEditor editor, ImportedAnimatable obj, int sourceIndex, bool visible, bool locked, bool undoable)
            {
                if (obj == null) return;
                obj.SetVisibilityOfSource(editor, sourceIndex, visible, locked, undoable);
            }
            public void SetVisibilityOfSource(AnimationEditor editor, ImportedAnimatable obj, AnimationSource source, bool visible, bool locked, bool undoable)
            {
                if (obj == null) return;
                obj.SetVisibilityOfSource(editor, source, visible, locked, undoable);
            }
            
            public void SetActiveObject(AnimationEditor editor, int index, bool skipIfAlreadyActive = true, bool updateUI = true, bool stopPlayback = true)
            {
                if (importedObjects == null) return;
                index = Mathf.Min(index, importedObjects.Count - 1); 

                ImportedAnimatable importedObj = null;

                if (index >= 0) importedObj = importedObjects[index];
                if (importedObj != null && importedObj.listCategory != null) importedObj.listCategory.Expand(); 

                if ((skipIfAlreadyActive && activeObjectIndex != index) || !skipIfAlreadyActive)
                {

                    if (stopPlayback && editor.IsPlayingEntirety && activeObjectIndex != index) editor.Stop(false); 
                    activeObjectIndex = index;

                    if (importedObj != null)
                    {
                        importedObj.SetVisibility(editor, true, importedObj.IsLocked, false);
                        editor.SetActiveAnimator(importedObj.animator);
                    } 
                    else
                    {
                        editor.SetActiveAnimator(null);
                    }

                    editor.OnSetActiveObject(importedObj);
                }

                if (updateUI) editor.RefreshAnimatableListUI();

                editor.RefreshBoneGroupVisibility();

                editor.RefreshRootObjects();
            }

            [Obsolete]
            public void Reload(AnimationEditor editor)
            {
                if (importedObjects == null) return;

                foreach (var obj in importedObjects)
                {
                    if (obj == null) continue;
                    if (obj.instance != null)
                    {
                        GameObject.Destroy(obj.instance);
                    }
                    if (editor.importedAnimatablesList != null && obj.listCategory != null)
                    {
                        editor.importedAnimatablesList.DeleteCategory(obj.listCategory);
                    }
                }

                foreach (var obj in importedObjects)
                {
                    if (obj == null) continue;
                    var asset = AnimationLibrary.FindAnimatable(obj.id);
                    if (asset == null) continue;
                    obj.instance = GameObject.Instantiate(asset.Prefab);
                    Transform transform = obj.instance.transform;
                    transform.localPosition = Vector3.zero;
                    transform.localRotation = Quaternion.identity;
                    transform.localScale = Vector3.one;
                }
                
                SetActiveObject(editor, activeObjectIndex);
            }

            public void ImportNewAnimatable(AnimationEditor editor, string id, bool setAsActiveObject = true, bool undoable=false, bool markSessionDirty = true) => ImportNewAnimatable(editor, AnimationLibrary.FindAnimatable(id), setAsActiveObject, undoable, markSessionDirty);
            public void ImportNewAnimatable(AnimationEditor editor, AnimatableAsset animatable, bool setAsActiveObject=true, bool undoable=false, bool markSessionDirty = true)
            {
                if (animatable != null)
                {
                    if (importedObjects == null) importedObjects = new List<ImportedAnimatable>(); 

                    int i = 0;
                    foreach (var iobj in importedObjects) if (iobj != null && iobj.displayName.AsID().StartsWith(animatable.name.AsID())) i++;

                    var instance = AnimationEditor.AddAnimatableToScene(animatable, i);
                    AddAnimatable(editor, instance, -1, setAsActiveObject, markSessionDirty);
                    
                    editor.RefreshRootObjects();

                    if (undoable && instance != null)
                    {
                        editor.RecordRevertibleAction(new UndoableImportAnimatable(editor, instance.index, activeObjectIndex, instance));
                    }
                }
            }

            public void AddAnimatable(AnimationEditor editor, ImportedAnimatable animatable, int index = -1, bool setAsActiveObject = false, bool addToList=true, bool markSessionDirty = true)
            {
                if (animatable == null) return;
                if (importedObjects == null) importedObjects = new List<ImportedAnimatable>();

                if (animatable != null && animatable.instance != null)
                {
                    animatable.instance.SetActive(true);

                    var category = animatable.listCategory == null ? editor.importedAnimatablesList.AddNewCategory(animatable.displayName) : animatable.listCategory;
                    if (category == null)
                    {
                        GameObject.Destroy(animatable.instance);
                    }
                    else
                    {
                        if (addToList)
                        {
                            if (index < 0 || index >= importedObjects.Count)
                            {
                                animatable.index = importedObjects.Count;
                                importedObjects.Add(animatable);
                            }
                            else
                            {
                                animatable.index = index;
                                importedObjects.Insert(index, animatable);
                                RefreshImportedIndices(index);
                                if (index <= activeObjectIndex) activeObjectIndex++; 
                            }

                            editor.importedAnimatablesList.MoveCategory(category, animatable.index); 
                        }

                        animatable.listCategory = category;
                        int sourceCount = animatable.SourceCount;
                        if (sourceCount > 0)
                        {
                            for(int a = 0; a < sourceCount; a++)
                            {
                                var source = animatable.animationBank[a];
                                if (source == null) continue; 

                                source.index = a;
                                //source.CreateListMember(editor, animatable);
                                animatable.AddNewAnimationSource(editor, source, false, a, false, false); 
                            }
                        }
                        category.Expand();

                        var pointerProxy = category.gameObject.AddOrGetComponent<PointerEventsProxy>();
                        if (pointerProxy.OnRightClick == null) pointerProxy.OnRightClick = new UnityEvent(); else pointerProxy.OnRightClick.RemoveAllListeners();

                        #region Animatable Content Menu

                        pointerProxy.OnRightClick.AddListener(() =>
                        {
                            // Open context menu when animatable list object is right clicked
                            if (editor.contextMenuMain != null)
                            {
                                editor.OpenContextMenuMain();

                                var editPhysique = editor.contextMenuMain.FindDeepChildLiberal(_editPhysiqueContextMenuOptionName);
                                if (editPhysique != null)
                                {
                                    SetButtonOnClickAction(editPhysique, () =>
                                    {
                                        SetActiveObject(editor, animatable.index);
                                        editor.OpenPhysiqueEditor();
                                    });
                                    editPhysique.gameObject.SetActive(animatable.muscleController != null); 
                                }

                                var alignToView = editor.contextMenuMain.FindDeepChildLiberal(_alignToViewContextMenuOptionName);
                                if (alignToView != null)
                                {
                                    SetButtonOnClickAction(alignToView, () =>
                                    {
                                        SetActiveObject(editor, animatable.index);
                                        if (animatable.instance != null && editor.runtimeEditor != null && editor.runtimeEditor.EditorCamera != null)
                                        {
                                            editor.runtimeEditor.EditorCamera.transform.GetPositionAndRotation(out var pos, out var rot);
                                            animatable.instance.transform.SetPositionAndRotation(pos, rot);
                                            if (animatable.cameraProxy != null) animatable.cameraProxy.fieldOfView = CameraProxy._defaultFieldOfView;
                                            var scale = animatable.instance.transform.localScale;
                                            animatable.instance.transform.localScale = new Vector3(scale.x, scale.y, editor.GetCameraSettings().fieldOfView / CameraProxy._defaultFieldOfView); 
                                        }
                                    });
                                    alignToView.gameObject.SetActive(animatable.cameraProxy != null);
                                }

                                var alignView = editor.contextMenuMain.FindDeepChildLiberal(_alignViewContextMenuOptionName);
                                if (alignView != null)
                                {
                                    SetButtonOnClickAction(alignView, () =>
                                    {
                                        SetActiveObject(editor, animatable.index);
                                        if (animatable.instance != null && editor.runtimeEditor != null && editor.runtimeEditor.EditorCamera != null)
                                        {
                                            animatable.instance.transform.GetPositionAndRotation(out var pos, out var rot);
                                            editor.runtimeEditor.EditorCamera.transform.SetPositionAndRotation(pos, rot);
                                            if (animatable.cameraProxy != null) editor.SetCameraFOV(animatable.cameraProxy.ScaledFieldOfView); 
                                        }
                                    });
                                    alignView.gameObject.SetActive(animatable.cameraProxy != null);
                                }
                            }

                        });

                        #endregion

                        var button = category.gameObject.GetComponent<Button>();
                        var tabButton = category.gameObject.GetComponent<UITabButton>();
                        if (button != null)
                        {
                            if (button.onClick == null) button.onClick = new Button.ButtonClickedEvent();
                            button.onClick.RemoveAllListeners();
                            button.onClick.AddListener(() =>
                            {
                                SetActiveObject(editor, animatable.index);
                            });
                        }
                        if (tabButton != null)
                        {
                            if (tabButton.OnClick == null) tabButton.OnClick = new UnityEvent();
                            tabButton.OnClick.RemoveAllListeners();
                            tabButton.OnClick.AddListener(() =>
                            {
                                SetActiveObject(editor, animatable.index);
                            });
                        }

                        var expand = category.rectTransform.FindDeepChildLiberal("Expand");
                        if (expand != null)
                        {
                            SetButtonOnClickAction(expand, () =>
                            {
                                expand.gameObject.SetActive(false);
                                category.Expand();
                            });
                            expand.gameObject.SetActive(false);
                        }
                        var retract = category.rectTransform.FindDeepChildLiberal("Retract");
                        if (retract != null)
                        {
                            SetButtonOnClickAction(retract, () =>
                            {
                                retract.gameObject.SetActive(false);
                                category.Retract();
                            });
                            expand.gameObject.SetActive(true);
                        }

                        var options = category.rectTransform.FindDeepChildLiberal("Options");
                        if (options != null)
                        {
                            SetButtonOnClickActionByName(options, "Add", () =>
                            {
                                SetActiveObject(editor, animatable.index);
                                editor.OpenNewAnimationWindow();
                            });
                            SetButtonOnClickActionByName(options, "Delete", () =>
                            {
                                void Delete()
                                {
                                    editor.RemoveAnimatable(animatable, false, true); 
                                }

                                if (animatable.animationBank != null && animatable.animationBank.Count > 0)
                                {
                                    editor.ShowPopupYesNo($"DELETE {animatable.displayName}", $"Are you sure you want to delete {animatable.displayName} and its {(animatable.animationBank == null ? 0 : animatable.animationBank.Count)} animations?", Delete, null);
                                } 
                                else
                                {
                                    Delete();
                                }

                            });
                        }

                        var rt_visOn = category.rectTransform.FindDeepChildLiberal(AnimationEditor._visibilityOnTag);
                        var rt_locked = category.rectTransform.FindDeepChildLiberal(AnimationEditor._lockedTag);
                        var rt_visOff = category.rectTransform.FindDeepChildLiberal(AnimationEditor._visibilityOffTag);
                        void RefreshVisibilityButtons()
                        {
                            if (rt_visOn != null) rt_visOn.gameObject.SetActive(animatable.Visible && !animatable.IsLocked);
                            if (rt_locked != null) rt_locked.gameObject.SetActive(animatable.IsLocked);
                            if (rt_visOff != null) rt_visOff.gameObject.SetActive(!animatable.Visible && !animatable.IsLocked);  
                        }

                        animatable.refreshVisibilityButtons = RefreshVisibilityButtons;
                        CustomEditorUtils.SetButtonOnClickAction(rt_visOn, () =>
                        {
                            animatable.SetVisibility(editor, true, true, true);
                        }, true, true, false);
                        CustomEditorUtils.SetButtonOnClickAction(rt_locked, () =>
                        {
                            animatable.SetVisibility(editor, false, false, true);
                        }, true, true, false);
                        CustomEditorUtils.SetButtonOnClickAction(rt_visOff, () =>
                        {
                            animatable.SetVisibility(editor, true, false, true);
                        }, true, true, false);

                        animatable.SetVisibility(editor, animatable.Visible, animatable.IsLocked, false);
                         
                        if (animatable.animator != null) animatable.animator.applyRootMotion = false; // ensure root motion is not being evaluated.
                        if (setAsActiveObject) SetActiveObject(editor, animatable.index, true, false);
                        editor.RefreshAnimatableListUI();
                    }

                    if (markSessionDirty) editor.MarkSessionDirty(); 
                }
            }
            public void RefreshImportedIndices(int startIndex = 0)
            {
                if (importedObjects == null) return;

                for (int i = startIndex; i < importedObjects.Count; i++)
                {
                    importedObjects[i].index = i;
                }
            }
            public bool RemoveAnimatable(AnimationEditor editor, ImportedAnimatable animatable, bool destroy, bool undoable = false)
            {
                if (animatable == null || importedObjects == null) return false;

                if (animatable.index < 0 || animatable.index >= importedObjects.Count) animatable.index = importedObjects.IndexOf(animatable);         

                return RemoveAnimatable(editor, animatable.index, destroy, undoable);
            }
            public bool RemoveAnimatable(AnimationEditor editor, int index, bool destroy, bool undoable = false)
            {
                if (importedObjects == null || index < 0 || index >= importedObjects.Count) return false;

                if (editor.IsPlayingEntirety) editor.Pause(false);

                var obj = importedObjects[index];
                if (obj != null)
                {
                    if (obj.listCategory != null) 
                    { 
                        editor.importedAnimatablesList.DeleteCategory(obj.listCategory);
                        obj.listCategory = null;
                    }
                    int sourceCount = obj.SourceCount;
                    if (obj.SourceCount > 0)
                    {
                        for(int a = 0; a < sourceCount; a++)
                        {
                            var source = obj.animationBank[a];
                            if (source == null) continue;

                            source.listMember = null;
                        }
                    }

                    obj.index = -1;
                    if (destroy) 
                    {
                        obj.Destroy();   
                    } 
                    else
                    {
                        if (obj.instance != null) obj.instance.SetActive(false);
                        if (undoable) editor.RecordRevertibleAction(new UndoableRemoveAnimatable(editor, index, activeObjectIndex, obj));
                    }
                    
                }
                importedObjects.RemoveAt(index);

                RefreshImportedIndices(index);
                if (activeObjectIndex == index) SetActiveObject(editor, index); else if (index < activeObjectIndex) activeObjectIndex--;
                 
                editor.MarkSessionDirty();

                return true;
            }

            public AnimationSource CreateNewAnimationSource(AnimationEditor editor, string animationName, float length, bool undoable) => CreateNewAnimationSource(editor, activeObjectIndex, animationName, length, undoable);
            public AnimationSource CreateNewAnimationSource(AnimationEditor editor, int animatableIndex, string animationName, float length, bool undoable)
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return null;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return null;

                return animatable.CreateNewAnimationSource(editor, animationName, length, undoable);
            }

            public AnimationSource LoadNewAnimationSource(AnimationEditor editor, int animatableIndex, string displayName, CustomAnimation animationToLoad, bool undoable)
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return null;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return null;

                return animatable.LoadNewAnimationSource(editor, displayName, animationToLoad, undoable);
            }
            public AnimationSource LoadNewAnimationSource(AnimationEditor editor, int animatableIndex, string animationName, bool undoable) 
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return null;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return null;

                return animatable.LoadNewAnimationSource(editor, animationName, undoable);
            }
            public AnimationSource LoadNewAnimationSource(AnimationEditor editor, int animatableIndex, PackageIdentifier package, string animationName, bool undoable) 
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return null;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return null;

                return animatable.LoadNewAnimationSource(editor, package, animationName, undoable);
            }
            public void AddNewAnimationSource(AnimationEditor editor, int animatableIndex, AnimationSource source, bool undoable)
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return;

                animatable.AddNewAnimationSource(editor, source, undoable);
            }

            public void RemoveAnimationSource(AnimationEditor editor, int animatableIndex, AnimationSource source, bool undoable)
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return;

                animatable.RemoveAnimationSource(editor, source, undoable);
            }
            public void RemoveAnimationSource(AnimationEditor editor, int animatableIndex, int index, bool undoable)
            {
                if (animatableIndex < 0 || importedObjects == null || animatableIndex >= importedObjects.Count) return;
                var animatable = importedObjects[animatableIndex];
                if (animatable == null) return;

                animatable.RemoveAnimationSource(editor, index, undoable);
            }

            public void End(AnimationEditor editor)
            {
                if (editor == null) return;

                if (editor.runtimeEditor != null) editor.runtimeEditor.DeselectAll();
                if (editor.importedAnimatablesList != null) editor.importedAnimatablesList.Clear();

                if (importedObjects != null)
                {
                    foreach(var obj in importedObjects)
                    {
                        if (obj == null) continue;

                        if (obj.animationBank != null)
                        {
                            foreach (var source in obj.animationBank) source.listMember = null;
                        }
                        obj.listCategory = null;
                        obj.Destroy();
                    }
                }
            }
              
            #region Mirroring Mode
            public MirroringMode mirroringMode;
            public void SetMirroringMode(MirroringMode mode) => mirroringMode = mode;
            public void SetMirroringMode(int mode) => mirroringMode = (MirroringMode)mode;
            public void SetMirroringMode(string mode)
            {
                if (Enum.TryParse<MirroringMode>(mode, out var result)) mirroringMode = result;
            }
            #endregion

        }

        public const string _sessionNameDateFormat = "MM-dd-yyyy_HH-mm";
        public void StartFreshSession() 
        {
            if (currentSession != null && currentSession.IsDirty)
            {
                ShowPopupConfirmation("Current session has unsaved changes that will be lost. Are you sure?", () => StartNewSession());
            }
            else StartNewSession(); 
        }
        public Session StartNewSession(string name = null)
        {
            if (currentSession != null) EndCurrentSession();

            if (string.IsNullOrWhiteSpace(name)) name = DateTime.Now.ToString(_sessionNameDateFormat);

            var session = new Session(name);
            CurrentSession = new Session(name);

            RefreshRootObjects();
            SetActiveObject(-1, false, true);

            ClearUndoHistory();

            SyncSaveButton(session);

            return session;
        }
        public Session LoadSession(Session.Serialized session) => LoadSession(session.AsOriginalType());
        public Session LoadSession(Session session)
        {
            if (currentSession != null) EndCurrentSession();
            
            CurrentSession = session;
            currentSession.RefreshImportedIndices();
            if (currentSession.importedObjects != null)
            {
                for(int a = 0; a < currentSession.importedObjects.Count; a++)
                {
                    var animatable = currentSession.importedObjects[a];
                    if (animatable == null) continue; 
                    currentSession.AddAnimatable(this, animatable, a, false, false, false); // creates list members and listeners                
                }
            }
            
            RefreshRootObjects();

            ApplyWindowStates(currentSession);

            SetPlaybackMode(currentSession.playbackMode, false); 
            UIWindowStateTracker.BeginRestore(); // Open methods called below bring windows to the front; that must not overwrite the saved order
            try
            {
                SetActiveObject(currentSession.activeObjectIndex, false);
                RefreshRestoredWindows();
                ReapplyWindowOrder();
            }
            finally { UIWindowStateTracker.EndRestore(); }


            ClearUndoHistory();

            SyncSaveButton(currentSession);

            return currentSession;
        }
        public void EndCurrentSession()
        {
            if (currentSession != null) currentSession.End(this);
            currentSession = null;
        }
        public void MarkSessionDirty()
        {
            if (currentSession != null) currentSession.IsDirty = true;
            SyncSaveButton();
        }

        public static Session LoadSessionFromFile(FileInfo file, SwoleLogger logger = null) => LoadSessionFromFile(file.FullName, logger);
        public static Session LoadSessionFromFile(string path, SwoleLogger logger = null) => LoadSessionFromFileInternal(true, path, logger).GetAwaiter().GetResult();
        public static Task<Session> LoadSessionFromFileAsync(FileInfo file, SwoleLogger logger = null) => LoadSessionFromFileAsync(file.FullName, logger);
        public static Task<Session> LoadSessionFromFileAsync(string path, SwoleLogger logger = null) => LoadSessionFromFileInternal(false, path, logger);
        async static private Task<Session> LoadSessionFromFileInternal(bool sync, string path, SwoleLogger logger = null)
        {
            try
            {
                byte[] data = sync ? File.ReadAllBytes(path) : await File.ReadAllBytesAsync(path);
                ContentManager.TryLoadType<Session>(out Session session, default, data, Path.GetDirectoryName(path), null, null, null, logger);

                return session;
            } 
            catch(Exception ex)
            {
                logger?.LogError($"Error while attempting to load session from '{path}'");
                logger?.LogError(ex);
            }

            return null;
        }

        public static bool SaveSession(DirectoryInfo dir, Session session, SwoleLogger logger = null) => SaveSession(dir.FullName, session, logger);
        public static bool SaveSession(string directoryPath, Session session, SwoleLogger logger = null) => SaveSessionInternal(true, directoryPath, session, logger).GetAwaiter().GetResult();
        public static Task<bool> SaveSessionAsync(DirectoryInfo dir, Session session, SwoleLogger logger = null) => SaveSessionAsync(dir.FullName, session, logger);
        public static Task<bool> SaveSessionAsync(string directoryPath, Session session, SwoleLogger logger = null) => SaveSessionInternal(false, directoryPath, session, logger);
        async private static Task<bool> SaveSessionInternal(bool sync, string directoryPath, Session session, SwoleLogger logger = null)
        {

            if (session == null)
            {
                logger?.LogWarning($"Tried to save null session to '{directoryPath}'");
                return false; 
            }

            try
            {

                if (string.IsNullOrWhiteSpace(session.name)) session.name = DateTime.Now.ToString(_sessionNameDateFormat);

                string fullPath = Path.Combine(directoryPath, $"{session.name}.{ContentManager.fileExtension_Generic}");

                string json = swole.Engine.ToJson(session, true);
                byte[] bytes = DefaultJsonSerializer.StringEncoder.GetBytes(json);

                if (sync) File.WriteAllBytes(fullPath, bytes); else await File.WriteAllBytesAsync(fullPath, bytes);
                return true;

            }
            catch (Exception ex)
            {

                logger?.LogError($"Error while attempting to save session '{session.name}' to '{directoryPath}'");
                logger?.LogError(ex);

            }
            return false;
        }

        #region Animation Baking

        private AnimationBake animationBake;
        public bool IsBakingAnimation => animationBake != null && !animationBake.IsComplete;

        public AnimationBake BeginAnimationBake(ImportedAnimatable targetObj, AnimationBake.MixedAnimationReference[] animationsToBake, string newAnimationName, AnimationBakeType bakeType,  Action<AnimationBake> OnComplete = null, Action<AnimationBake> OnCancel = null, List<CustomAnimation> bakedAnimations = null)
        {
            if (animationsToBake == null)
            {
                OnCancel?.Invoke(null);
                return null;
            }

            animationBake = new AnimationBake(targetObj.animator, targetObj.animator, animationsToBake, targetObj.RestPose, null);
            animationBake.insertionFrameDelay = 3;

            animationBake.bakeRootMotion = false;

            IEnumerator Bake()
            {
                bool wasOverridingUpdateCalls = targetObj.animator.OverrideUpdateCalls;
                targetObj.animator.ResetToPreInitializedBindPose();

                yield return null;

                animationBake.Initialize(newAnimationName, bakeType, null, null);

                yield return null;

                bool cancel = false;

                if (progressBar != null)
                {
                    progressBar.gameObject.SetActive(true);
                    progressBar.SetAsLastSibling();

                    var popup = progressBar.GetComponentInChildren<UIPopup>(true);
                    if (popup != null)
                    {
                        popup.Elevate();
                        if (popup.OnClose == null) popup.OnClose = new UnityEvent();
                        popup.OnClose.RemoveAllListeners();
                        popup.OnClose.AddListener(() => cancel = true);
                    }
                }
                SetVisualAnimationBakeProgress(0f);

                targetObj.animator.enabled = true;
                targetObj.animator.SetOverrideUpdateCalls(false);

                yield return null;

                while (!cancel && !ProgressAnimationBake())
                {
                    yield return null;
                }

                targetObj.animator.SetOverrideUpdateCalls(wasOverridingUpdateCalls);

                if (progressBar != null) progressBar.gameObject.SetActive(false);

                if (cancel)
                {
                    OnCancel?.Invoke(animationBake);
                }
                else
                {
                    if (bakedAnimations != null) bakedAnimations.Add(animationBake.OutputAnimation);
                    OnComplete?.Invoke(animationBake);
                }
            }

            StartCoroutine(Bake());

            return animationBake;
        }
        public bool ProgressAnimationBake()
        {
            if (animationBake == null) return true;

            if (animationBake.ProgressBake())
            {
                animationBake.Complete();
                return true;
            }

            SetVisualAnimationBakeProgress(animationBake.Progress);

            return false;
        }

        #endregion

        public const float maxAnimationLength = 600;
        public void OpenNewAnimationWindow()
        {
            if (newAnimationWindow == null || currentSession == null) return;

            InputField[] fields = newAnimationWindow.gameObject.GetComponentsInChildren<InputField>(true);
            foreach (var field in fields) if (field != null && field.contentType != InputField.ContentType.DecimalNumber && field.contentType != InputField.ContentType.IntegerNumber) field.text = string.Empty;

            TMP_InputField[] fieldsTMP = newAnimationWindow.gameObject.GetComponentsInChildren<TMP_InputField>(true);
            foreach (var field in fieldsTMP) if (field != null && field.contentType != TMP_InputField.ContentType.DecimalNumber && field.contentType != TMP_InputField.ContentType.IntegerNumber) field.text = string.Empty;

            UIPopupMessageFadable errorMessage = newAnimationWindow.GetComponentInChildren<UIPopupMessageFadable>(true);
            UIPopup popup = newAnimationWindow.GetComponentInChildren<UIPopup>(true);

            Transform tempTransform;

            var bakeSourceRoot = newAnimationWindow.FindDeepChildLiberal("BakeSource");

            tempTransform = bakeSourceRoot == null ? null : bakeSourceRoot.FindDeepChildLiberal("BakeTarget");
            var bakeTargetDropdown = tempTransform != null ? tempTransform.GetComponentInChildren<UIDynamicDropdown>() : null;
            if (bakeTargetDropdown != null) 
            {
                bakeTargetDropdown.ClearMenuItems();
                if (currentSession.importedObjects != null)
                {
                    foreach(var obj in currentSession.importedObjects)
                    {
                        if (obj == null) continue;
                        bakeTargetDropdown.CreateNewMenuItem(obj.displayName, true, true);
                    }
                }
            }

            tempTransform = bakeSourceRoot == null ? null : bakeSourceRoot.FindDeepChildLiberal("Sources");
            var bakeSourcesList = tempTransform != null ? tempTransform.GetComponentInChildren<UIRecyclingList>() : null;
            if (bakeSourcesList != null)
            {
                bakeSourcesList.Clear(true); 

                CustomEditorUtils.SetButtonOnClickActionByName(tempTransform, "addSource", () =>
                {
                    OpenBrowseAnimationsWindow(browseAnimationsWindow, (CustomAnimation selection) => 
                    {
                        var activeObj = currentSession.ActiveObject;
                        if (activeObj == null || activeObj.animationBank == null) return;

                        activeObj.TryGetSource(selection.Name, out var targetSource);

                        bakeSourcesList.AddNewMember(selection.Name, null, true, (UIRecyclingList.MemberData memberData, GameObject instance) =>
                        {
                            if (instance == null) return;

                            CustomEditorUtils.SetButtonOnClickActionByName(instance, "remove", () => 
                            {
                                bakeSourcesList.RemoveMember(memberData);
                                bakeSourcesList.Refresh();
                            });

                            var mixSlider = instance.GetComponentInChildren<Slider>(true);
                            if (mixSlider != null)
                            {
                                if (memberData.storage is float storedMix) 
                                { 
                                    mixSlider.value = storedMix;
                                } 
                                else
                                {
                                    mixSlider.value = targetSource == null ? 1f : targetSource.Mix;
                                }          
                                
                                if (mixSlider.onValueChanged == null) mixSlider.onValueChanged = new Slider.SliderEvent();
                                mixSlider.onValueChanged.RemoveAllListeners();
                                mixSlider.onValueChanged.AddListener((float val) =>
                                {
                                    memberData.storage = val;
                                });
                            }

                        }, targetSource == null ? 1f : targetSource.Mix);

                        if (browseAnimationsWindow != null) browseAnimationsWindow.gameObject.SetActive(false);
                    }, 

                    "Source Animation", 
                    
                    (UICategorizedList animationsList, AddSelectableAnimationDelegate addListMember) =>
                    {
                        var activeObj = currentSession.ActiveObject;
                        if (activeObj == null || activeObj.animationBank == null) return;

                        var cat = animationsList.AddOrGetCategory(activeObj.displayName);
                        cat.Expand();

                        for (int a = 0; a < activeObj.animationBank.Count; a++)
                        {
                            var source = activeObj.animationBank[a];
                            if (source == null) continue;

                            if (bakeSourcesList.HasMemberWithName(source.DisplayName)) continue; 

                            addListMember(source.DisplayName, source.rawAnimation, cat);
                        }
                    });
                });
            }

            var create = newAnimationWindow.FindDeepChildLiberal("Create");
            void Create()
            {
                var dropdown = newAnimationWindow.FindDeepChildLiberal("SourceDropDown");
                if (dropdown != null)
                {
                    var selection = dropdown.FindDeepChildLiberal("Current-Text");
                    if (selection != null)
                    {
                        var selectionText = GetComponentText(selection);
                        if (selectionText == "new")
                        {
                            var selectionRoot = newAnimationWindow.FindDeepChildLiberal("NewSource");
                            if (selectionRoot != null)
                            {
                                string animName = "null";
                                float animLength = 1f;

                                var name = selectionRoot.FindDeepChildLiberal("Name");
                                if (name != null) animName = GetInputFieldText(name);
                                var length = selectionRoot.FindDeepChildLiberal("LengthInput");
                                if (length != null)
                                {
                                    string animLengthText = GetInputFieldText(length);
                                    if (!float.TryParse(animLengthText, out animLength)) animLength = 1f;
                                }

                                if (string.IsNullOrWhiteSpace(animName))
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("Animation name cannot be empty!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }
                                else if (animLength <= 0)
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("Animation length must be greater than zero!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }
                                else if (animLength > maxAnimationLength)
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("Animation length cannot be greater than 600 (10 minutes)!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }

                                var source = CreateNewAnimationSource(animName, animLength, true);
                                if (source == null)
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("An unkown error occurred").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }
                            }
                        }
                        else if (selectionText == "import")
                        {
                            string packageString = string.Empty;
                            string animName = string.Empty;

                            var selectionRoot = newAnimationWindow.FindDeepChildLiberal("ImportSource");
                            if (selectionRoot != null)
                            {
                                var name = selectionRoot.FindDeepChildLiberal("Name");
                                if (name != null) animName = GetInputFieldText(name);
                                var package = selectionRoot.FindDeepChildLiberal("Package");
                                if (package != null) packageString = GetInputFieldText(package);

                                if (string.IsNullOrWhiteSpace(animName))
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("Animation name cannot be empty!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }

                                if (!LoadNewAnimationSource(animName, true, out AnimationSource source, new PackageIdentifier(packageString)) || source == null)
                                {
                                    if (errorMessage != null) errorMessage.SetMessage($"Failed to load animation '{animName}'{(string.IsNullOrEmpty(packageString) ? "" : $" from package '{packageString}'")}!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show();
                                    return;
                                }
                            }
                        } 
                        else if (selectionText == "bake")
                        {
                            string animName = string.Empty;

                            var selectionRoot = newAnimationWindow.FindDeepChildLiberal("BakeSource");
                            if (selectionRoot != null)
                            {
                                var name = selectionRoot.FindDeepChildLiberal("Name");
                                if (name != null) animName = GetInputFieldText(name);

                                if (string.IsNullOrWhiteSpace(animName))
                                {
                                    if (errorMessage != null) errorMessage.SetMessage("Animation name cannot be empty!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show(); 
                                    return;
                                }

                                if (bakeSourcesList != null)
                                {
                                    if (bakeSourcesList.Count <= 0)
                                    {
                                        if (errorMessage != null) errorMessage.SetMessage("No source animations added to bake from!").SetDisplayTime(errorMessage.DefaultDisplayTime).Show(); 
                                        return;
                                    }

                                    var settingsRoot = selectionRoot.FindDeepChildLiberal("settings");

                                    var activeObj = currentSession.ActiveObject;
                                    if (activeObj == null || activeObj.animationBank == null) return;

                                    List<AnimationBake.MixedAnimationReference> toBake = new List<AnimationBake.MixedAnimationReference>();
                                    for(int a = 0; a < bakeSourcesList.Count; a++)
                                    {
                                        var member = bakeSourcesList.GetMember(a);
                                        activeObj.TryGetSource(member.name, out var targetSource);
                                        if (targetSource == null || targetSource.rawAnimation == null) continue;

                                        float mix = 1f;
                                        if (member.storage is float storedMix) mix = storedMix;

                                        toBake.Add(new AnimationBake.MixedAnimationReference()
                                        {
                                            animation = targetSource.CompiledAnimation,
                                            mix = mix
                                        });
                                    }
                                    if (toBake.Count > 0)
                                    {
                                        var bakeSettings = ModelEditor.AnimationBakeSettings.ReadFromUI(selectionRoot, settingsRoot);

                                        void BakeAnim() 
                                        {
                                            var bake = BeginAnimationBake(activeObj, toBake.ToArray(), animName, bakeSettings.bakeType, (AnimationBake bakeObj) =>
                                            {
                                                if (bakeObj != null && bakeObj.OutputAnimation != null)
                                                {
                                                    activeObj.LoadNewAnimationSource(this, animName, bakeObj.OutputAnimation, true);
                                                }
                                            }, null, null);

                                            bake.optimizeKeys = bakeSettings.optimizeKeys;
                                            bake.optimizationTolerancePosition = bakeSettings.optimizationTolerancePosition;
                                            bake.optimizationToleranceRotation = bakeSettings.optimizationToleranceRotation;
                                            bake.optimizationToleranceScale = bakeSettings.optimizationToleranceScale;

                                            bake.bakeFkToIk = bakeSettings.bakeFkToIk;
                                            bake.forceBakeIkPosition = bakeSettings.forceBakeIkPosition;
                                            bake.samplesPerKey = bakeSettings.samplesPerKey;
                                            bake.resampleIntervalPos = bakeSettings.resampleIntervalPos;
                                            bake.resampleIntervalRot = bakeSettings.resampleIntervalRot;
                                            bake.resampleIntervalScale = bakeSettings.resampleIntervalScale;
                                        }

                                        BakeAnim();
                                    }
                                }
                            }
                        }
                    }
                }

                popup.Close(); 
            }
            SetButtonOnClickAction(create, Create);

            SetButtonOnClickActionByName(newAnimationWindow, "BrowseAnimations", () =>
            {
                OpenBrowseAnimationsWindow((CustomAnimation toImport) =>
                {
                    var selectionRoot = newAnimationWindow.FindDeepChildLiberal("ImportSource");
                    if (selectionRoot != null)
                    {
                        var name = selectionRoot.FindDeepChildLiberal("Name");
                        if (name != null) SetInputFieldText(name, toImport.Name);
                        var package = selectionRoot.FindDeepChildLiberal("Package");
                        if (package != null) SetInputFieldText(package, toImport.PackageInfo.GetIdentityString());
                    }

                    browseAnimationsWindow.gameObject.SetActive(false);
                }, "PACKAGED ANIMATIONS");
            });

            newAnimationWindow.gameObject.SetActive(true); 
            newAnimationWindow.SetAsLastSibling();
            popup?.Elevate();
        }

        public delegate void ImportAnimationDelegate(CustomAnimation anim);      
        public delegate UICategorizedList.Member AddSelectableAnimationDelegate(string name, CustomAnimation anim, UICategorizedList.Category category);
        public delegate void AddSelectableAnimationsToListDelegate(UICategorizedList list, AddSelectableAnimationDelegate onAddCallback);
        public void OpenBrowseAnimationsWindow(ImportAnimationDelegate callback, string title) => OpenBrowseAnimationsWindow(browseAnimationsWindow, callback, title);
        public static void OpenBrowseAnimationsWindow(RectTransform browseAnimationsWindow, ImportAnimationDelegate callback, string title)
        {
            OpenBrowseAnimationsWindow(browseAnimationsWindow, callback, title, (UICategorizedList animationsList, AddSelectableAnimationDelegate addListMember) =>
            {
                for (int a = 0; a < ContentManager.LocalPackageCount; a++)
                {
                    var pkg = ContentManager.GetLocalPackage(a);
                    if (pkg == null) continue;

                    var cat = animationsList.AddOrGetCategory(pkg.GetIdentityString());
                    foreach (var content in pkg.Content)
                    {
                        if (content == null || !typeof(CustomAnimation).IsAssignableFrom(content.AssetType)) continue;

                        addListMember(content.Name, content.Asset as CustomAnimation, cat);
                    }
                    if (cat.Members == null || cat.Members.Count <= 0) animationsList.DeleteCategory(cat);
                }
                for (int a = 0; a < ContentManager.ExternalPackageCount; a++)
                {
                    var pkg = ContentManager.GetExternalPackage(a);
                    if (pkg.content == null) continue;

                    var cat = animationsList.AddOrGetCategory(pkg.GetIdentityString());
                    foreach (var content in pkg.Content)
                    {
                        if (content == null || !typeof(CustomAnimation).IsAssignableFrom(content.AssetType)) continue;

                        addListMember(content.Name, content.Asset as CustomAnimation, cat);
                    }
                    if (cat.Members == null || cat.Members.Count <= 0) animationsList.DeleteCategory(cat);
                }
            });
        }
        public void OpenBrowseAnimationsWindow(ImportAnimationDelegate callback, string title, AddSelectableAnimationsToListDelegate addToList) => OpenBrowseAnimationsWindow(browseAnimationsWindow, callback, title, addToList);
        public static void OpenBrowseAnimationsWindow(RectTransform browseAnimationsWindow, ImportAnimationDelegate callback, string title, AddSelectableAnimationsToListDelegate addToList)
        {
            if (browseAnimationsWindow == null) return;

            browseAnimationsWindow.gameObject.SetActive(true); 
            browseAnimationsWindow.SetAsLastSibling();

            CustomEditorUtils.SetComponentTextByName(browseAnimationsWindow, str_title, title);

            var animationsList = browseAnimationsWindow.GetComponentInChildren<UICategorizedList>(true);
            if (animationsList != null)
            {
                CustomEditorUtils.SetInputFieldOnValueChangeActionByName(browseAnimationsWindow, "search", (string str) =>
                {
                    animationsList.FilterMembersAndCategoriesByStartString(str, false);
                });

                animationsList.Clear(true);
                addToList(animationsList, (string name, CustomAnimation anim, UICategorizedList.Category category) =>
                {
                    void OnClick()
                    {
                        callback?.Invoke(anim);
                    }

                    return animationsList.AddNewListMember(name, category, OnClick);
                });
            }
        }

        public void ImportNewAnimatable(string id, bool setAsActiveObject = true, bool undoable=false, bool markSessionDirty = true)
        {
            if (currentSession == null) currentSession = StartNewSession();
            currentSession.ImportNewAnimatable(this, id, setAsActiveObject, undoable, markSessionDirty);
        }
        public void ImportNewAnimatable(AnimatableAsset animatable, bool setAsActiveObject = true, bool undoable=false, bool markSessionDirty = true)
        {
            if (currentSession == null) currentSession = StartNewSession();
            currentSession.ImportNewAnimatable(this, animatable, setAsActiveObject, undoable, markSessionDirty);
        }
        public void AddAnimatable(ImportedAnimatable animatable, int index = -1, bool setAsActiveObject = false, bool addToList=true, bool markSessionDirty = true)
        {
            if (currentSession == null) currentSession = StartNewSession();
            currentSession.AddAnimatable(this, animatable, index, setAsActiveObject, addToList, markSessionDirty);
        }
        public void RefreshImportedIndices(int startIndex = 0)
        {
            if (currentSession == null) currentSession = StartNewSession();
            currentSession.RefreshImportedIndices(startIndex);
        }
        public bool RemoveAnimatable(ImportedAnimatable animatable, bool destroy, bool undoable=false)
        {
            if (currentSession == null) return false;
            return currentSession.RemoveAnimatable(this, animatable, destroy, undoable);
        }
        public bool RemoveAnimatable(int index, bool destroy, bool undoable = false)
        {
            if (currentSession == null) return false;
            return currentSession.RemoveAnimatable(this, index, destroy, undoable);
        }

        protected Session currentSession;
        public Session CurrentSession
        {
            get => currentSession;
            set
            {
                currentSession = value;
                if (currentSession != null)
                {
                    if (currentSession.windowStates == null) SyncWindowStatesToSession(); // Fresh sessions adopt the current layout
                    SetMirroringMode(currentSession.mirroringMode);
                    SetMiscSettings(currentSession.Settings);
                    SetCameraSettings(currentSession.CameraSettings);
                }
            }
        }

        public void SetActiveObject(int index, bool skipIfAlreadyActive = true, bool updateUI = true, bool stopPlayback = true)
        {
            if (currentSession == null) return;
            currentSession.SetActiveObject(this, index, skipIfAlreadyActive, updateUI, stopPlayback);
        }

        protected readonly List<GameObject> tempGameObjects = new List<GameObject>();
        /// <summary>
        /// Called by the current session whenever the active object is changed
        /// </summary>
        protected void OnSetActiveObject(ImportedAnimatable activeObj) 
        {
            if (boneGroupWindow != null && boneGroupWindow.gameObject.activeSelf) OpenBoneGroupWindow();
            if (ikGroupWindow != null && ikGroupWindow.gameObject.activeSelf) OpenIKGroupWindow();
            if (physiqueEditorWindow != null)
            {
                if (activeObj == null || activeObj.instance == null)
                {
                    physiqueEditorWindow.gameObject.SetActive(false);
                } 
                else if (physiqueEditorWindow.gameObject.activeSelf)
                {
                    var character = activeObj.instance.GetComponentInChildren<MuscularRenderedCharacter>(true);
                    if (character == null)
                    {
                        physiqueEditorWindow.gameObject.SetActive(false);
                    } 
                    else 
                    {
                        var editor = PhysiqueEditor;
                        if (editor != null) editor.Character = character;
                    }
                }
            }

            if (activeObj != null)
            {
                if (activeObj.selectedBoneIndices != null)
                {
                    tempGameObjects.Clear(); 
                    foreach (var selectedBoneIndex in activeObj.selectedBoneIndices) if (selectedBoneIndex >= 0 && selectedBoneIndex < renderedBonesManager.poseableBones.Count && renderedBonesManager.poseableBones[selectedBoneIndex].transform != null) tempGameObjects.Add(renderedBonesManager.poseableBones[selectedBoneIndex].transform.gameObject);

                    runtimeEditor.DeselectAll();
                    runtimeEditor.Select(tempGameObjects);

                }
            }

            RefreshTimeline();
        }

        public const string _activeTag = "active";
        public const string _activeMainTag = "activemain";
        public const string _syncedTag = "synced";
        public const string _outofsyncTag = "outofsync";
        public const string _outdatedTag = "outdated";
        public const string _unboundTag = "unbound";
        public const string _lockedTag = "locked";
        public const string _visibilityOnTag = "visibilityOn";
        public const string _visibilityOffTag = "visibilityOff";
        public void RefreshAnimatableListUI()
        {
            if (importedAnimatablesList == null) return;

            for (int a = 0; a < importedAnimatablesList.CategoryCount; a++)
            {
                var category = importedAnimatablesList[a];
                if (category == null || category.rectTransform == null) continue;

                var childT = category.rectTransform.FindDeepChildLiberal(_activeTag);
                if (childT != null) childT.gameObject.SetActive(false); 

                if (category.Members == null) continue;
                for (int b = 0; b < category.Members.Count; b++)
                {
                    var member = category.Members[b];
                    if (member == null || member.rectTransform == null) continue;

                    childT = member.rectTransform.FindDeepChildLiberal(_activeTag);
                    if (childT != null) childT.gameObject.SetActive(false);

                    childT = member.rectTransform.FindDeepChildLiberal(_activeMainTag);
                    if (childT != null) childT.gameObject.SetActive(false);

                    childT = member.rectTransform.FindDeepChildLiberal(_syncedTag);
                    if (childT != null) childT.gameObject.SetActive(false);
                    childT = member.rectTransform.FindDeepChildLiberal(_outofsyncTag);
                    if (childT != null) childT.gameObject.SetActive(false);
                    childT = member.rectTransform.FindDeepChildLiberal(_outdatedTag);
                    if (childT != null) childT.gameObject.SetActive(false);
                    childT = member.rectTransform.FindDeepChildLiberal(_unboundTag);
                    if (childT != null) childT.gameObject.SetActive(true); 
                }
            }

            if (currentSession != null && currentSession.importedObjects != null)
            {
                for (int a = 0; a < currentSession.importedObjects.Count; a++)
                {
                    var obj = currentSession.importedObjects[a];
                    if (obj == null) continue;

                    if (obj.listCategory != null && obj.listCategory.rectTransform != null)
                    {
                        var queryT = obj.listCategory.rectTransform.FindDeepChildLiberal(_visibilityOnTag);
                        if (queryT != null) queryT.gameObject.SetActive(obj.Visible && !obj.IsLocked); 
                        queryT = obj.listCategory.rectTransform.FindDeepChildLiberal(_lockedTag);
                        if (queryT != null) queryT.gameObject.SetActive(obj.IsLocked);
                        queryT = obj.listCategory.rectTransform.FindDeepChildLiberal(_visibilityOffTag);
                        if (queryT != null) queryT.gameObject.SetActive(!obj.Visible && !obj.IsLocked); 
                    }  

                    if (obj.animationBank != null)
                    {
                        for (int b = 0; b < obj.animationBank.Count; b++)
                        {
                            var source = obj.animationBank[b];
                            if (source == null) continue;

                            source.SetMix(null, source.GetMixRaw()/*source.previewLayer == null ? 1 : source.previewLayer.mix*/, true, true, false);

                            if (source.listMember == null || source.listMember.rectTransform == null) continue;
                            var rT = source.listMember.rectTransform;

                            Transform childT;

                            childT = source.listMember.rectTransform.FindDeepChildLiberal(_visibilityOnTag);
                            if (childT != null) childT.gameObject.SetActive(source.Visible && !source.IsLocked);
                            childT = source.listMember.rectTransform.FindDeepChildLiberal(_lockedTag);
                            if (childT != null) childT.gameObject.SetActive(source.IsLocked);
                            childT = source.listMember.rectTransform.FindDeepChildLiberal(_visibilityOffTag);
                            if (childT != null) childT.gameObject.SetActive(!source.Visible && !source.IsLocked);

                            if (swole.FindContentPackage(source.package, out ContentPackage pkg, out _) == swole.PackageActionResult.Success) // Change icon of save button based on the source's export state
                            {
                                void IsSynced()
                                {
                                    childT = rT.FindDeepChildLiberal(_syncedTag); // Assets are synced
                                    if (childT != null) childT.gameObject.SetActive(true);
                                }
                                void IsNotSynced()
                                {
                                    childT = rT.FindDeepChildLiberal(_outofsyncTag); // Changes need to be synced
                                    if (childT != null) childT.gameObject.SetActive(true);
                                }
                                void IsOutdated()
                                {
                                    childT = rT.FindDeepChildLiberal(_outdatedTag); // Linked content is newer
                                    if (childT != null) childT.gameObject.SetActive(true);
                                }

                                if (string.IsNullOrWhiteSpace(source.syncedName)) source.syncedName = source.DisplayName;

                                if (pkg.TryFind<CustomAnimation>(out var linkedAnim, source.syncedName))
                                {
                                    EvaluateAnimationAssetLink(source, linkedAnim, IsSynced, IsNotSynced, IsOutdated);
                                }
                                else
                                {
                                    IsNotSynced();
                                }

                                childT = rT.FindDeepChildLiberal(_unboundTag);
                                if (childT != null) childT.gameObject.SetActive(false);
                            }

                        }
                    }

                    var activeSource = obj.CurrentSource;
                    if (activeSource == null || activeSource.listMember == null || activeSource.listMember.rectTransform == null) continue; 

                    var active = activeSource.listMember.rectTransform.FindDeepChildLiberal(_activeTag);
                    if (active != null) active.gameObject.SetActive(true);

                }

                var activeObj = currentSession.ActiveObject;
                if (activeObj != null && activeObj.listCategory != null)
                {
                    var active = activeObj.listCategory.rectTransform == null ? null : activeObj.listCategory.rectTransform.FindDeepChildLiberal(_activeTag);
                    if (active != null) active.gameObject.SetActive(true);

                    var activeAnim = activeObj.CurrentSource;
                    if (activeAnim != null && activeAnim.listMember != null)
                    {
                        active = activeAnim.listMember.rectTransform == null ? null : activeAnim.listMember.rectTransform.FindDeepChildLiberal(_activeMainTag);
                        if (active != null) active.gameObject.SetActive(true);
                    }

                }
            }
        }

        protected void DeselectAll()
        {
            runtimeEditor.DeselectAll();
        }

        protected void OnSelectionChange(List<GameObject> fullSelection, List<GameObject> newlySelected, List<GameObject> deselected)
        {
            bool refreshTimeline = false;
            if (newlySelected != null && newlySelected.Count > 0)
            {
                GameObject lastSelected = null;
                int i = newlySelected.Count - 1;
                while(lastSelected == null && i >= 0)
                {
                    lastSelected = newlySelected[i];
                    i--;
                }
                if (lastSelected != null)
                {
                    int boneIndex = renderedBonesManager.FindPoseableBoneIndex(lastSelected); 
                    if (boneIndex >= 0)
                    {
                        selectedBoneUI = boneIndex;
                        refreshTimeline = true;
                    }
                }
            }

            if ((newlySelected != null && newlySelected.Count > 0) || (deselected != null && deselected.Count > 0)) refreshTimeline = true;  

            var activeObj = ActiveAnimatable;
            if (activeObj != null && fullSelection != null)
            {
                if (activeObj.selectedBoneIndices == null) activeObj.selectedBoneIndices = new List<int>(); 
                activeObj.selectedBoneIndices.Clear();

                foreach (var selectedObj in fullSelection)
                {
                    int boneIndex = renderedBonesManager.FindPoseableBoneIndex(selectedObj);
                    if (boneIndex >= 0)
                    {
                        activeObj.selectedBoneIndices.Add(boneIndex);
                    }
                }
            }

            if (refreshTimeline)
            {
                RefreshTimeline();
            }
        }

        private static readonly HashSet<GameObject> objectSetA = new HashSet<GameObject>();
        public static void OnPreSelectCustomize(int selectReason, List<GameObject> toSelect, List<GameObject> toIgnore)
        {

            objectSetA.Clear();
            
            foreach(var obj in toSelect)
            {
                if (obj == null) continue;

                var proxy = obj.GetComponent<SelectionProxy>();
                if (proxy == null && obj.transform.parent != null) proxy = obj.transform.parent.GetComponent<SelectionProxy>();
                if (proxy != null)
                {
                    if (proxy.includeSelf && (!proxy.onlyActive || (proxy.onlyActive && obj.activeSelf))) objectSetA.Add(obj);
                    foreach (var selected in proxy.toSelect) if (!proxy.onlyActive || (proxy.onlyActive && selected.activeSelf)) objectSetA.Add(selected);
                } 
                else
                {
                    objectSetA.Add(obj); 
                }
            }

            toSelect.Clear();
            toSelect.AddRange(objectSetA);
        }

        public class PoseableBone
        {
            public string name;
            public int parent;
            public Transform transform;
            public Transform rootSelectable;
            public ChildBone[] children;

            public void SetActive(bool active)
            {
                if (rootSelectable != null) rootSelectable.gameObject.SetActive(active);
                if (children != null)
                {
                    foreach (var child in children)
                        if (child.leafSelectable != null)
                        {
                            bool childActive = true;
                            if (child.rootSelectable != null) childActive = child.rootSelectable.gameObject.activeSelf;

                            child.leafSelectable.gameObject.SetActive(active && childActive); 
                        }
                }
            }
            public void SetLeafActive(Transform childBone, bool active, bool ignoreChildActiveState = false)
            {
                if (children != null)
                {
                    foreach (var child in children) 
                        if (child.leafSelectable != null && child.transform == childBone) 
                        {
                            bool childActive = true;
                            if (!ignoreChildActiveState && child.rootSelectable != null) 
                            {           
                                childActive = child.rootSelectable.gameObject.activeSelf; 
                            }

                            child.leafSelectable.gameObject.SetActive(active && childActive);
                            break;
                        }
                }
            }
        }

        public struct ChildBone
        {
            public int index;
            public Transform transform;
            public Transform rootSelectable;
            public Transform leafSelectable;
        }

        public static void AlignLeafTransform(Transform leaf, Transform childBone)
        {
            leaf.localPosition = Vector3.zero;
            leaf.localRotation = Quaternion.FromToRotation(Vector3.up, childBone.localPosition.normalized);
            leaf.localScale = new Vector3(1, childBone.localPosition.magnitude, 1);
        }

        private static readonly List<GameObject> _boneQuery = new List<GameObject>();
        public int SelectedBoneCount
        {
            get
            {
                if (runtimeEditor == null) return 0;
                _boneQuery.Clear();
                runtimeEditor.QueryActiveSelection(_boneQuery);

                int count = 0; 
                foreach (var bone in _boneQuery) if (bone != null && renderedBonesManager.FindPoseableBoneIndex(bone) >= 0) count++;
                _boneQuery.Clear();

                return count;
            }
        }

        public void IgnorePreviewObjects()
        {
            if (currentSession == null) return;

            tempGameObjects.Clear();

            if (currentSession.importedObjects != null)
            {
                foreach (var obj in currentSession.importedObjects)
                {
                    if (obj.animator == null) continue;
                    tempGameObjects.Add(obj.animator.gameObject);   
                }
            }

            IgnorePreviewObjects(runtimeEditor, tempGameObjects);
        }
        public static void IgnorePreviewObjects(RuntimeEditor runtimeEditor, IEnumerable<GameObject> objectsToIgnore)
        {
            runtimeEditor.DisableSceneUpdates = true;
            runtimeEditor.DisableMultiSelect = true;
#if BULKOUT_ENV
            var rtScene = RTScene.Get;
            if (rtScene != null)
            {
                if (objectsToIgnore != null)
                {
                    foreach (var obj in objectsToIgnore)
                    {
                        if (obj == null) continue;
                        rtScene.SetRootObjectIgnored(obj, true);    
                    }
                }
            }
#endif
        }
         
        public void StopIgnoringPreviewObjects()
        {
            if (currentSession == null) return;

            tempGameObjects.Clear();

            if (currentSession.importedObjects != null)
            {
                foreach (var obj in currentSession.importedObjects)
                {
                    if (obj.animator == null) continue;
                    tempGameObjects.Add(obj.animator.gameObject);
                }
            }

            StopIgnoringPreviewObjects(runtimeEditor, tempGameObjects);
        }
        public static void StopIgnoringPreviewObjects(RuntimeEditor runtimeEditor, IEnumerable<GameObject> objectsToIgnore)
        {
            runtimeEditor.DisableSceneUpdates = false;
            runtimeEditor.DisableMultiSelect = false; 
#if BULKOUT_ENV
            var rtScene = RTScene.Get;
            if (rtScene != null)
            {
                if (objectsToIgnore != null)
                {
                    foreach (var obj in objectsToIgnore)
                    {
                        if (obj == null) continue;
                        rtScene.SetRootObjectIgnored(obj, false);  
                    }
                }
            }
#endif
        }

        protected CustomAnimator activeAnimator;
        public CustomAnimator ActiveAnimator => activeAnimator;

        public class RenderedBonesManager : IDisposable
        {

            public GameObject boneRootPrototype;
            public GameObject boneLeafPrototype;

            public PrefabPool boneRootPool;
            private bool boneRootPoolIsLocal;

            public PrefabPool boneLeafPool;
            private bool boneLeafPoolIsLocal;

            public RenderedBonesManager(GameObject boneRootPrototype, GameObject boneLeafPrototype, PrefabPool boneRootPool = null, PrefabPool boneLeafPool = null)
            {
                this.boneRootPrototype = boneRootPrototype;
                this.boneLeafPrototype = boneLeafPrototype;

                if (boneRootPool == null) 
                {
                    boneRootPool = new GameObject("boneRootPool").AddComponent<PrefabPool>();
                    boneRootPoolIsLocal=true;
                }
                boneRootPool.Reinitialize(boneRootPrototype, PoolGrowthMethod.Incremental, 1, 1, 2048);

                if (boneLeafPool == null) 
                {
                    boneLeafPool = new GameObject("boneLeafPool").AddComponent<PrefabPool>();
                    boneLeafPoolIsLocal=true;
                }
                boneLeafPool.Reinitialize(boneLeafPrototype, PoolGrowthMethod.Incremental, 1, 1, 2048);

                this.boneRootPool = boneRootPool;
                this.boneLeafPool = boneLeafPool;
            }

            private readonly Dictionary<Color, Mesh> coloredRoots = new Dictionary<Color, Mesh>();
            private readonly Dictionary<Color, Mesh> coloredLeaves = new Dictionary<Color, Mesh>();
            public void DisposeColoredMeshes()
            {
                foreach (var pair in coloredRoots) if (pair.Value != null) Destroy(pair.Value);
                foreach (var pair in coloredLeaves) if (pair.Value != null) Destroy(pair.Value);

                coloredRoots.Clear();
                coloredLeaves.Clear();
            }
            public void Dispose()
            {
                DisposeColoredMeshes();

                if (boneRootPool != null)
                {
                    if (boneRootPoolIsLocal) GameObject.Destroy(boneRootPool.gameObject);
                    boneRootPool = null;
                }

                if (boneLeafPool != null)
                {
                    if (boneLeafPoolIsLocal) GameObject.Destroy(boneLeafPool.gameObject);
                    boneLeafPool = null;
                }
            }

            public Mesh GetColoredRootMesh(Color color)
            {
                if (coloredRoots.TryGetValue(color, out var mesh)) return mesh;

                var filter = boneRootPrototype.GetComponentInChildren<MeshFilter>();
                mesh = MeshUtils.DuplicateMesh(filter == null || filter.sharedMesh == null ? UnityPrimitiveMesh.Get(PrimitiveType.Sphere) : filter.sharedMesh);
                Color[] vcolors = new Color[mesh.vertexCount];
                for (int a = 0; a < vcolors.Length; a++) vcolors[a] = color;
                mesh.colors = vcolors;
                coloredRoots[color] = mesh;

                return mesh;
            }
            public Mesh GetColoredLeafMesh(Color color)
            {
                if (coloredLeaves.TryGetValue(color, out var mesh)) return mesh;

                var filter = boneLeafPrototype.GetComponentInChildren<MeshFilter>();
                mesh = MeshUtils.DuplicateMesh(filter == null || filter.sharedMesh == null ? UnityPrimitiveMesh.Get(PrimitiveType.Cylinder) : filter.sharedMesh);
                Color[] vcolors = new Color[mesh.vertexCount];
                for (int a = 0; a < vcolors.Length; a++) vcolors[a] = color;
                mesh.colors = vcolors;
                coloredLeaves[color] = mesh;

                return mesh;
            }

            public readonly List<PoseableBone> poseableBones = new List<PoseableBone>();
            public int FindPoseableBoneIndex(string boneName)
            {
                for (int i = 0; i < poseableBones.Count; i++) if (poseableBones[i].name == boneName || poseableBones[i].transform.name == boneName) return i;
                boneName = boneName.AsID();
                for (int i = 0; i < poseableBones.Count; i++) if (poseableBones[i].name.AsID() == boneName || poseableBones[i].transform.name.AsID() == boneName) return i;
                return -1;
            }
            public int FindPoseableBoneIndex(GameObject obj) => FindPoseableBoneIndex(obj.transform);
            public int FindPoseableBoneIndex(Transform boneTransform)
            {
                for (int i = 0; i < poseableBones.Count; i++) if (poseableBones[i].transform == boneTransform || poseableBones[i].rootSelectable == boneTransform) return i;
                return -1;
            }
            public PoseableBone FindPoseableBone(Transform boneTransform)
            {
                int i = FindPoseableBoneIndex(boneTransform);
                return i < 0 ? null : poseableBones[i];
            }

            public readonly List<GameObject> visibleRootBones = new List<GameObject>();
            public readonly List<GameObject> visibleLeafBones = new List<GameObject>();

            public void Clear()
            {

                foreach (GameObject obj in visibleRootBones) if (obj != null)
                    {
                        boneRootPool.Release(obj);
                        obj.transform.SetParent(null);
                        obj.SetActive(false);
                    }
                foreach (GameObject obj in visibleLeafBones) if (obj != null)
                    {
                        boneLeafPool.Release(obj);
                        obj.transform.SetParent(null);
                        obj.SetActive(false);
                    }

                visibleRootBones.Clear();
                visibleLeafBones.Clear();

                poseableBones.Clear();

            }

        }

        private RenderedBonesManager renderedBonesManager;
        public delegate Color PoseableBoneColorOverrideDelegate(PoseableRig.BoneInfo boneInfo, Transform bone);
        public static bool TryCreatePoseableBone(CustomAnimator animator, Transform bone, int boneOverlayLayer, RenderedBonesManager renderedBonesManager, out PoseableBone poseableBone, bool overrideColor = false, Color colorOverride = default)
        {
            PoseableBoneColorOverrideDelegate colorOverride_ = overrideColor ? ((PoseableRig.BoneInfo boneInfo, Transform bone) => colorOverride) : null;
            return TryCreatePoseableBone(animator, bone, boneOverlayLayer, renderedBonesManager, out poseableBone, colorOverride_);
        }
        public static bool TryCreatePoseableBone(CustomAnimator animator, Transform bone, int boneOverlayLayer, RenderedBonesManager renderedBonesManager, out PoseableBone poseableBone, PoseableBoneColorOverrideDelegate colorOverride)
        {
            poseableBone = null;

            if (bone == null || !animator.avatar.TryGetBoneInfo(bone.name, animator.FindBoneTransform, out var boneInfo)) return false;

            if (renderedBonesManager.boneRootPool.TryGetNewInstance(out GameObject rootInst))
            {

                var nonDefaultParentBoneInfo = animator.avatar.GetNonDefaultParentBoneInfo(bone, animator.FindBoneTransform, out var nonDefaultParentBone);

                var boneGroup = animator.avatar.GetBoneGroup(boneInfo.isDefault && nonDefaultParentBoneInfo.defaultChildrenToSameGroup ? nonDefaultParentBoneInfo.boneGroup : boneInfo.boneGroup);
                var filter = rootInst.GetComponentInChildren<MeshFilter>();
                if (filter != null) filter.sharedMesh = renderedBonesManager.GetColoredRootMesh(colorOverride == null ? boneGroup.color : colorOverride(boneInfo, bone));

                var proxy = rootInst.AddOrGetComponent<SelectionProxy>();
                proxy.includeSelf = false;
                if (proxy.toSelect == null) proxy.toSelect = new List<GameObject>();
                proxy.toSelect.Clear();
                proxy.toSelect.Add(bone.gameObject);

                renderedBonesManager.visibleRootBones.Add(rootInst);
                rootInst.SetLayerAllChildren(boneOverlayLayer);

                var rootT = rootInst.transform;
                rootT.SetParent(bone, false);
                rootT.localPosition = boneInfo.offset;//Vector3.zero;
                rootT.localRotation = Quaternion.identity;
                float scale = nonDefaultParentBoneInfo.scale * nonDefaultParentBoneInfo.childScale * (boneInfo.isDefault ? 1f : boneInfo.scale); 
                rootT.localScale = new Vector3(scale, scale, scale);

                int parentIndex = -1;
                if (bone.parent != null) parentIndex = renderedBonesManager.FindPoseableBoneIndex(bone.parent);
                PoseableBone parentPoseable = null;
                if (parentIndex >= 0)
                {
                    parentPoseable = renderedBonesManager.poseableBones[parentIndex];
                    if (parentPoseable.children != null)
                    {
                        for (int a = 0; a < parentPoseable.children.Length; a++)
                        {
                            var child = parentPoseable.children[a];
                            if (child.transform != bone) continue;

                            child.rootSelectable = rootT;
                            parentPoseable.children[a] = child;
                            break;
                        }
                    }
                }

                bool isIkFk = animator.avatar.IsIkBoneFkEquivalent(animator.avatar.Remap(bone.name), out var ikBone);
                Transform ikBoneTransform = null;
                if (isIkFk)
                {
                    int ind = renderedBonesManager.FindPoseableBoneIndex(ikBone.name);
                    if (ind >= 0)
                    {
                        var ikPosable = renderedBonesManager.poseableBones[ind];
                        if (ikPosable != null && ikPosable.transform != null) ikBoneTransform = ikPosable.transform; else isIkFk = false;
                    }
                    else
                    {
                        isIkFk = false;
                    }
                }

                boneInfo.dontDrawChildConnections = boneInfo.isDefault ? nonDefaultParentBoneInfo.dontDrawChildConnections : boneInfo.dontDrawChildConnections; // inherit from first non-default parent if not defined

                ChildBone[] children = null;
                int childCount = bone.childCount;
                //if (!boneInfo.dontDrawChildConnections)
                //{
                children = new ChildBone[childCount];
                for (int j = 0; j < children.Length; j++)
                {
                    var childBone = bone.GetChild(j);

                    if (childBone == null) continue;

                    int childIndex = renderedBonesManager.FindPoseableBoneIndex(childBone);
                    PoseableBone childPoseable = null;
                    if (childIndex >= 0)
                    {
                        childPoseable = renderedBonesManager.poseableBones[childIndex];
                        childPoseable.parent = renderedBonesManager.poseableBones.Count;
                    }

                    if (!animator.avatar.IsPoseableBone(childBone.name, animator.FindBoneTransform) || !animator.avatar.TryGetBoneInfo(childBone.name, animator.FindBoneTransform, out var childBoneInfo) || (childBoneInfo.dontDrawConnection || (boneInfo.dontDrawChildConnections && childBoneInfo.isDefault))) continue;

                    if (renderedBonesManager.boneLeafPool.TryGetNewInstance(out GameObject leafInst))
                    {
                        var filterLeaf = leafInst.GetComponentInChildren<MeshFilter>();
                        if (filterLeaf != null) filterLeaf.sharedMesh = renderedBonesManager.GetColoredLeafMesh(colorOverride == null ? boneGroup.color : colorOverride(boneInfo, bone));

                        var proxyLeaf = leafInst.AddOrGetComponent<SelectionProxy>(); 
                        proxyLeaf.includeSelf = false;
                        if (proxyLeaf.toSelect == null) proxyLeaf.toSelect = new List<GameObject>();
                        proxyLeaf.toSelect.Clear();
                        proxyLeaf.toSelect.Add(bone.gameObject);
                        if (isIkFk)
                        {
                            proxyLeaf.onlyActive = true;
                            proxyLeaf.toSelect.Add(ikBoneTransform.gameObject);
                        }


                        renderedBonesManager.visibleLeafBones.Add(leafInst);
                        leafInst.SetLayerAllChildren(boneOverlayLayer);

                        var leafT = leafInst.transform;
                        leafT.SetParent(bone, false);
                        AlignLeafTransform(leafT, childBone);

                        children[j] = new ChildBone() { index = childIndex, transform = childBone, leafSelectable = leafT, rootSelectable = childPoseable == null ? null : childPoseable.rootSelectable };
                    }
                }
                //}
                //else
                //{

                //    for (int j = 0; j < childCount; j++)
                //    {
                //        var childBone = bone.GetChild(j);

                //        if (childBone == null) continue;

                //        int childIndex = FindPoseableBoneIndex(childBone);
                //        if (childIndex >= 0) poseableBones[childIndex].parent = poseableBones.Count;
                //    }
                //}

                poseableBone = new PoseableBone() { name = animator.RemapBoneName(bone.name), rootSelectable = rootT, transform = bone, parent = parentIndex, children = children };
                renderedBonesManager.poseableBones.Add(poseableBone);
            }

            return true;
        }

        public void SetActiveAnimator(CustomAnimator animator)
        {
            if (activeAnimator == animator) return;

            recordingStates.Clear();
            if (renderedBonesManager != null) renderedBonesManager.Clear();

            if (activeAnimator != null && activeAnimator.IkManager != null) activeAnimator.IkManager.PostLateUpdate -= RecordChanges;           

            overrideRecordCall = false;
            activeAnimator = animator;

            if (animator != null && animator.Bones != null)
            {
                if (animator.IkManager != null) 
                { 
                    animator.IkManager.PostLateUpdate += RecordChanges;
                    overrideRecordCall = true; 
                }

                if (animator.Bones != null)
                {
                    var bones = animator.Bones.bones;
                    if (bones != null)
                    {

                        for (int i = 0; i < bones.Length; i++)
                        {
                            var bone = bones[i];
                            TryCreatePoseableBone(animator, bone, boneOverlayLayer, renderedBonesManager, out _); 
                        }
                    }
                }
            }

            RefreshBoneKeyDropdowns();
            RefreshBoneCurveDropdowns();
            RefreshTimeline();
        }

        public AnimationSource CreateNewAnimationSource(string animationName, float length, bool undoable)
        {
            if (currentSession == null) return null;
            return currentSession.CreateNewAnimationSource(this, animationName, length, undoable);
        }
        public bool LoadNewAnimationSource(string animationName, bool undoable, out AnimationSource source, PackageIdentifier package=default)
        {
            source = null;
            if (currentSession == null) return false;

            source = currentSession.LoadNewAnimationSource(this, currentSession.activeObjectIndex, package, animationName, undoable);
            return source != null;
        }

        public void RemoveAnimationSource(int animatableIndex, AnimationSource source, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.RemoveAnimationSource(this, animatableIndex, source, undoable);
        }
        public void RemoveAnimationSource(int animatableIndex, int index, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.RemoveAnimationSource(this, animatableIndex, index, undoable);
        }

        public void SetVisibilityOfObject(int index, bool visible, bool locked, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.SetVisibilityOfObject(this, index, visible, locked, undoable);
        }
        public void SetVisibilityOfObject(ImportedAnimatable obj, bool visible, bool locked, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.SetVisibilityOfObject(this, obj, visible, locked, undoable);
        }
        public void SetVisibilityOfSource(int animatableIndex, int sourceIndex, bool visible, bool locked, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.SetVisibilityOfSource(this, animatableIndex, sourceIndex, visible, locked, undoable);
        }
        public void SetVisibilityOfSource(ImportedAnimatable obj, int sourceIndex, bool visible, bool locked, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.SetVisibilityOfSource(this, obj, sourceIndex, visible, locked, undoable);
        }
        public void SetVisibilityOfSource(ImportedAnimatable obj, AnimationSource source, bool visible, bool locked, bool undoable)
        {
            if (currentSession == null) return;
            currentSession.SetVisibilityOfSource(this, obj, source, visible, locked, undoable);  
        }

        protected struct LockedTransform
        {
            public Transform transform;
            public Vector3 lockedWorldPosition;
            public Quaternion lockedWorldRotation;
            public bool Snapback()
            {
                if (transform == null) return false;

                transform.GetPositionAndRotation(out var currentPos, out var currentRot);
                transform.SetPositionAndRotation(lockedWorldPosition, lockedWorldRotation);

                return currentPos != lockedWorldPosition || currentRot != lockedWorldRotation;
            }
        }

        protected List<LockedTransform> lockedTransforms = new List<LockedTransform>();
        public bool IsTransformLocked(Transform transform)
        {
            if (transform == null) return false;

            foreach (var lockedTransform in lockedTransforms) if (lockedTransform.transform == transform) return true;
            return false;
        }
        public void LockTransform(Transform transform)
        {
            if (transform == null) return;
            lockedTransforms.RemoveAll(i => i.transform == null || i.transform == transform);

            lockedTransforms.Add(new LockedTransform() { transform = transform, lockedWorldPosition = transform.position, lockedWorldRotation = transform.rotation });
        }
        public void UnlockTransform(Transform transform)
        {
            lockedTransforms.RemoveAll(i => i.transform == null || i.transform == transform);   
        }
        public void SnapbackLockedTransforms(List<Transform> affectedOutputTransforms = null/*, bool includeSelected = false*/) 
        {
            lockedTransforms.RemoveAll(i => i.transform == null);
             
            foreach (var lockedTransform in lockedTransforms)  
            {
                //if (lockedTransform.transform == null || (!includeSelected && runtimeEditor.IsSelected(lockedTransform.transform.gameObject))) continue;
                if (lockedTransform.Snapback()) 
                {
                    affectedOutputTransforms?.Add(lockedTransform.transform); 
                }
            }
        }

        #region Behaviour Loop

        public bool testSave;
        public bool testLoad;
        public string testPath;

        public bool testPlayback;
        public bool testPause;
        public bool testStop;
        public bool testScrub;
        public bool testInsert;
        public PlayMode testMode;

        public bool test;
        public bool testPlay;
        public bool testRunAnimator;

        public float testTime;

        public CustomAnimation testAnimation;

        private AnimationUtils.Pose restPose;
        private AnimationUtils.Pose lastPose;

        private CustomAnimationController testController;
        private bool playFlag;
        public override void OnUpdate()
        {
            if (!IsInitialized) return;

            PrepRecordingStates();

            if (string.IsNullOrWhiteSpace(testPath)) testPath = Application.persistentDataPath;
            if (currentSession != null && testSave)
            {
                testSave = false;
                if (!string.IsNullOrEmpty(testPath))
                {
                    SaveSession(testPath, currentSession, swole.DefaultLogger); 
                }
            }
            if (testLoad)
            {
                testLoad = false;
                if (!string.IsNullOrEmpty(testPath))
                {
                    var sesh = LoadSessionFromFile(testPath, swole.DefaultLogger);
                    if (sesh != null)
                    {
                        LoadSession(sesh); 
                    }
                }
            }

            if (testPlayback)
            {
                testPlayback = false;
                SetPlaybackMode(testMode); 
                Play(); 
            }
            if (testPause)
            {
                testPause = false;
                Pause();
            }
            if (testStop)
            {
                testStop = false;
                Stop();
            }
            if (testScrub)
            {
                testScrub = false;
                SetPlaybackMode(testMode);
                PlaySnapshot(testTime);
            }
            if (testInsert)
            {
                testInsert = false;
                var activeSource = CurrentSource;
                if (activeSource != null) activeSource.InsertKeyframes(true, true, ActiveAnimatable, testTime, (timelineWindow == null ? null : timelineWindow.CalculateFrameAtTimelinePosition));
            }
            Step();
            //
            if (test)
            {
                test = false;

                OpenAnimationEventsWindow(animationEventsWindow); 
                 
                /*var pose = new AnimationUtils.Pose(activeAnimator);
                if (restPose == null) restPose = pose;
                if (testAnimation == null) testAnimation = new CustomAnimation();

                pose.Insert(testAnimation, testTime, restPose, lastPose);
                lastPose = pose;
                testTime += 1;*/
            }
            if (testPlay)
            {
                testPlay = false;
                if (testAnimation != null && activeAnimator != null)
                {

                    if (testController != null) activeAnimator.RemoveControllerData(testController);
                    testAnimation.FlushJobData();

                    testController = ScriptableObject.CreateInstance<CustomAnimationController>();
                    testController.name = "test";
                    testController.animationReferences = new AnimationReference[] { new AnimationReference("testAnim", testAnimation, AnimationLoopMode.Loop) };

                    CustomAnimationLayer testLayer = new CustomAnimationLayer();
                    testLayer.name = "layer1";
                    testLayer.blendParameterIndex = -1;
                    testLayer.entryStateIndex = 0; 
                    testLayer.mix = 1;
                    testLayer.motionControllerIdentifiers = new MotionControllerIdentifier[] { new MotionControllerIdentifier() { index=0,type= MotionControllerType.AnimationReference } };
                    testLayer.IsAdditive = false;

                    CustomAnimationLayerState testState = new CustomAnimationLayerState() { name="testState", motionControllerIndex = 0 };

                    testLayer.states = new CustomAnimationLayerState[] { testState };

                    testController.layers = new CustomAnimationLayer[] { testLayer };

                    activeAnimator.ApplyController(testController); 

                }
            }
            if (testRunAnimator)
            {
                if (!playFlag)
                {
                    playFlag = true;
#if BULKOUT_ENV
                    RTScene.Get.SetRootObjectIgnored(activeAnimator.gameObject, true);
#endif
                }
                activeAnimator.UpdateStep(Time.deltaTime);
            } else if (playFlag)
            {
                playFlag = false;
#if BULKOUT_ENV
                RTScene.Get.SetRootObjectIgnored(activeAnimator.gameObject, false); 
#endif
            }
        }

        public override void OnLateUpdate()
        {
            if (!IsInitialized) return;

            LateStep();
            //
            if (testRunAnimator)
            {
                activeAnimator.LateUpdateStep(Time.deltaTime);
            }
            if (floorTransform != null)
            {
                Vector3 floorPos = floorTransform.position;

                Camera mainCam = Camera.main;
                if (mainCam != null)
                {
                    Vector3 camPos = mainCam.transform.position;
                    floorPos.x = camPos.x;
                    floorPos.z = camPos.z;
                }

                floorTransform.position = floorPos;
            }

            if (clickableOptions != null) foreach (var option in clickableOptions) if (option != null) option.Refresh(this);

            var currentSession = CurrentSession;
            if (!IsPlayingPreview && currentSession != null && currentSession.importedObjects != null)
            {
                foreach (var obj in currentSession.importedObjects)
                {
                    if (obj == null || obj.animator == null) continue;

                    obj.animator.SyncIKFK(true, true, true); 

                    // While paused the pose isn't reset each frame, so partial ik weights would make the solver creep the limb towards the ik pose over time. Force full weights.
                    var ikManager = obj.animator.IkManager;
                    if (ikManager != null)
                    {
                        for (int a = 0; a < ikManager.ControllerCount; a++)
                        {
                            var ik = ikManager[a];
                            if (ik == null) continue;

                            if (ik.GetWeight() != 1f) ik.SetWeight(1f);
                            if (ik.GetPositionWeight() != 1f) ik.SetPositionWeight(1f);
                            if (ik.GetRotationWeight() != 1f) ik.SetRotationWeight(1f);
                        }
                    }
                }

                SnapbackLockedTransforms();
            }

            if (!overrideRecordCall) RecordChanges(); 

            if (keyRelocationOffset != 0 && Time.frameCount - lastDragFrame > 6) // only relocate once the drag is finished
            {
                RelocateSelectedkeyframes(keyRelocationOffset); 
                keyRelocationOffset = 0;
            }
        } 

        public override void OnFixedUpdate(){}

        #endregion

        public ImportedAnimatable ActiveAnimatable
        {
            get
            {
                if (currentSession == null) return null;
                return currentSession.ActiveObject;
            }
        }
        public AnimationSource CurrentSource
        {
            get
            {
                var activeObj = ActiveAnimatable;
                if (activeObj == null) return null;

                return activeObj.CurrentSource;
            }
        }
        public CustomAnimation CurrentCompiledAnimation
        {
            get
            {
                var activeObj = ActiveAnimatable;
                if (activeObj == null) return null;

                return activeObj.CurrentCompiledAnimation;
            }
        }

        public CustomAnimationLayerState ActivePreviewState
        {
            get
            {
                var source = CurrentSource;
                if (source == null) return null;

                return source.PreviewState;  
            }
        }

        [Serializable]
        public enum PlayMode
        {
            Active_Only, Last_Edited, All, Active_All
        }

        public PlayMode PlaybackMode 
        { 
            get
            {
                var sesh = CurrentSession;
                if (sesh == null) return PlayMode.Active_Only;

                return sesh.playbackMode;
            }

            set => SetPlaybackMode(value);
        }

        public struct UndoableSetPlaybackMode : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public PlayMode prevMode, mode;

            public UndoableSetPlaybackMode(AnimationEditor editor, PlayMode prevMode, PlayMode mode)
            {
                this.editor = editor;
                this.prevMode = prevMode;
                this.mode = mode;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetPlaybackMode(mode, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                editor.SetPlaybackMode(prevMode, false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo()
            {
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public void SetPlaybackMode(int mode) => SetPlaybackMode(mode, true);
        public void SetPlaybackMode(int mode, bool undoable) => SetPlaybackMode((PlayMode)mode, undoable);
        public void SetPlaybackMode(PlayMode mode) => SetPlaybackMode(mode, true);
        public void SetPlaybackMode(PlayMode mode, bool undoable)
        {
            if (isPlaying) Pause(undoable);

            var sesh = CurrentSession;
            if (sesh == null) return;

            var prevPlaybackMode = sesh.playbackMode;
            sesh.playbackMode = mode;
 
            if (playModeDropdownRoot != null)
            {
                SetComponentTextByName(playModeDropdownRoot, _currentTextObjName, sesh.playbackMode.ToString().ToLower());
            }

            if (IsRecording) RefreshRecordingButton();

            if (undoable) RecordRevertibleAction(new UndoableSetPlaybackMode(this, prevPlaybackMode, sesh.playbackMode)); 
        }
        public void SetPlaybackActiveOnly() => SetPlaybackMode(PlayMode.Active_Only);
        public void SetPlaybackLastEdited() => SetPlaybackMode(PlayMode.Last_Edited); 
        public void SetPlaybackAll() => SetPlaybackMode(PlayMode.All);
        public void SetPlaybackActiveAll() => SetPlaybackMode(PlayMode.Active_All);

        [SerializeField]
        private float playbackPosition;
        public void SetPlaybackPosition(float pos)
        {
            playbackPosition = pos;
            if (timelineWindow != null) // Update timeline UI
            { 
                timelineWindow.SetScrubPosition(playbackPosition, false);
                timelineWindow.SetNonlinearScrubPosition(timelineWindow.GetNonlinearTimeFromTime(playbackPosition), false);
            } 
        }
        public float GetPlaybackPosition() => playbackPosition;
        public float PlaybackPosition
        {
            get => playbackPosition;
            set => SetPlaybackPosition(value);
        }

        public float playbackSpeed = 1;

        private bool isPlaying;
        private bool isSnapshot;
        public bool IsPlayingPreview => isPlaying;
        public bool IsPlayingEntirety => isPlaying && !isSnapshot;
        public bool IsPlayingSnapshot => isPlaying && isSnapshot;

        protected bool loop;
        public bool IsLooping 
        {
            get => loop;
            set => SetLooping(value);
        }
        public struct UndoableSetLooping : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public bool prevMode, mode;

            public UndoableSetLooping(AnimationEditor editor, bool prevMode, bool mode)
            {
                this.editor = editor;
                this.prevMode = prevMode;
                this.mode = mode;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetLooping(mode, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                editor.SetLooping(prevMode, false);
            }

            public void Perpetuate() { }
            public void PerpetuateUndo()
            {
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone; 
                return newState;
            }
        }
        public void ToggleLooping() => SetLooping(!loop, true);
        public void SetLooping(bool looping) => SetLooping(looping, true);
        public void SetLooping(bool looping, bool undoable)
        {
            bool prevLooping = loop;
            loop = looping;
            if (loopButton != null)
            {
                var inactive = loopButton.transform.FindDeepChildLiberal("inactive");
                var active = loopButton.transform.FindDeepChildLiberal("active");

                if (loop)
                {
                    inactive.gameObject.SetActive(false);
                    active.gameObject.SetActive(true);
                }
                else
                {
                    inactive.gameObject.SetActive(true);
                    active.gameObject.SetActive(false);
                }
            }

            if (undoable) RecordRevertibleAction(new UndoableSetLooping(this, prevLooping, loop));
        }

        protected bool useTimeCurve;
        public bool IsUsingTimeCurve
        {
            get => useTimeCurve;
            set => SetUseTimeCurve(value);
        }
        public struct UndoableSetUseTimeCurve : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public bool prevMode, mode;

            public UndoableSetUseTimeCurve(AnimationEditor editor, bool prevMode, bool mode)
            {
                this.editor = editor;
                this.prevMode = prevMode;
                this.mode = mode;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetUseTimeCurve(mode, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                editor.SetUseTimeCurve(prevMode, false); 
            }

            public void Perpetuate() { }
            public void PerpetuateUndo()
            {
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }
        public void ToggleUseTimeCurve() => SetUseTimeCurve(!useTimeCurve, true);
        public void SetUseTimeCurve(bool flag) => SetUseTimeCurve(flag, true);
        public void SetUseTimeCurve(bool flag, bool undoable)
        {
            if (IsPlayingEntirety) Pause(undoable);
            
            bool prevUseTimeCurve = useTimeCurve;
            useTimeCurve = flag;  
            
            if (timeCurveButton != null)
            {
                var inactive = timeCurveButton.transform.FindDeepChildLiberal("inactive");
                var active = timeCurveButton.transform.FindDeepChildLiberal("active"); 

                if (useTimeCurve)
                {
                    inactive.gameObject.SetActive(false);
                    active.gameObject.SetActive(true); 
                }
                else
                {
                    inactive.gameObject.SetActive(true);
                    active.gameObject.SetActive(false);
                }
            }

            RefreshTimeline();

            if (undoable) RecordRevertibleAction(new UndoableSetUseTimeCurve(this, prevUseTimeCurve, useTimeCurve));
        }

        private bool record;
        public bool IsRecording 
        {
            get => record;
            set => SetRecording(value, true); 
        }
        public bool RecordingIsPaused => record && PlaybackMode != PlayMode.Active_Only;
        public bool CanRecord => record && !RecordingIsPaused;

        public struct UndoableSetRecording : IRevertableAction
        {
            public bool ReapplyWhenRevertedTo => true;

            public AnimationEditor editor;
            public bool prevMode, mode;

            public UndoableSetRecording(AnimationEditor editor, bool prevMode, bool mode)
            {
                this.editor = editor;
                this.prevMode = prevMode;
                this.mode = mode;

                undoState = false;
            }

            public void Reapply()
            {
                if (editor == null) return;

                editor.SetRecording(mode, false);
            }

            public void Revert()
            {
                if (editor == null) return;

                editor.SetRecording(prevMode, false); 
            }

            public void Perpetuate() { }
            public void PerpetuateUndo()
            {
            }

            public bool undoState;
            public bool GetUndoState() => undoState;
            public IRevertableAction SetUndoState(bool undone)
            {
                var newState = this;
                newState.undoState = undone;
                return newState;
            }
        }

        public void ToggleRecording() => SetRecording(!record, true);

        public void SetRecording(bool recording) => SetRecording(recording, true);
        public void SetRecording(bool recording, bool undoable)
        {
            bool prevRecording = record;

            ForceApplyTransformStateChanges();
            record = recording;

            RefreshRecordingButton();

            if (undoable) RecordRevertibleAction(new UndoableSetRecording(this, prevRecording, record));
        }
        public void RefreshRecordingButton()
        {
            if (recordButton != null)
            {
                var inactive = recordButton.transform.FindDeepChildLiberal("inactive");
                var active = recordButton.transform.FindDeepChildLiberal("active");
                var paused = recordButton.transform.FindDeepChildLiberal("paused");

                if (record)
                {
                    inactive.gameObject.SetActive(false);
                    active.gameObject.SetActive(!RecordingIsPaused);  
                    paused.gameObject.SetActive(RecordingIsPaused);
                }
                else
                {
                    inactive.gameObject.SetActive(true);
                    active.gameObject.SetActive(false);
                    paused.gameObject.SetActive(false);
                }
            }
        }

        protected bool overrideRecordCall;
        protected class RecordingTransformState
        {
            public Transform transform;

            public Vector3 pos;
            public Quaternion rot;
            public Vector3 localScale;

            public int frameDelay;
            public int recordImmunityDelay;

            public RecordingTransformState(Transform t)
            {
                this.transform = t;
                t.GetLocalPositionAndRotation(out pos, out rot); 
                localScale = t.localScale; 
            }

            public bool HasChanged() => HasChanged(out _, out _, out _);
            public bool HasChanged(out Vector3 position, out Quaternion rotation, out Vector3 scale)
            {
                position = Vector3.zero;
                rotation = Quaternion.identity;
                scale = Vector3.one;
                if (transform == null) return false;

                transform.GetLocalPositionAndRotation(out position, out rotation);
                scale = transform.localScale;
                 
                if (pos != position || rot != rotation || localScale != scale) return true;  

                return false;
            }

            public bool CheckAndApplyChanges()
            {
                if (HasChanged(out var a, out var b, out var c))
                {
                    pos = a;
                    rot = b;
                    localScale = c;
                    return true; 
                }

                return false;
            }
        }
        protected readonly Dictionary<Transform, RecordingTransformState> recordingStates = new Dictionary<Transform, RecordingTransformState>();
        public void PrepRecordingStates()
        {
            if (IsPlayingPreview || !IsRecording) return;  

            var activeObj = ActiveAnimatable;
            if (activeObj == null) return;

            foreach(var bone in renderedBonesManager.poseableBones)
            {
                if (bone.transform == null) continue;

                if (!recordingStates.TryGetValue(bone.transform, out var state))
                {
                    state = new RecordingTransformState(bone.transform);
                    recordingStates[bone.transform] = state;
                }

                //state.CheckAndApplyChanges();
            }
        }
        protected void ForceApplyTransformStateChanges(int recordImmunityDelay = 2)
        {
            foreach (var pair in recordingStates) ForceApplyTransformStateChanges(pair.Key, recordImmunityDelay);
        }
        protected void ForceApplyTransformStateChanges(Transform transform, int recordImmunityDelay = 2)
        {
            if (recordingStates.TryGetValue(transform, out var state)) ForceApplyTransformStateChanges(state, recordImmunityDelay);
        }
        protected void ForceApplyTransformStateChanges(RecordingTransformState state, int recordImmunityDelay = 2)
        {
            state.frameDelay = 0;
            state.recordImmunityDelay = recordImmunityDelay;
            state.CheckAndApplyChanges();
        }
        /// <summary>
        /// Delay to wait until transform changes have stopped before recording them, instead of recording them every frame which causes stuttering
        /// </summary>
        public const int recordFrameDelay = 3;
        protected bool useReferencePoseForNextRecordStep;
        protected bool updateReferencePoseForNextRecordStep;
        protected bool nextRecordStepIsImmediate;
        protected int nextRecordStepDelay;
        public void RecordChanges() 
        {

            if (runtimeEditor == null) return;  

            if (nextRecordStepDelay > 0 || runtimeEditor.IsDraggingGizmo)
            {
                nextRecordStepDelay--; 
                return;
            }
            RecordChanges(!useReferencePoseForNextRecordStep, useReferencePoseForNextRecordStep, updateReferencePoseForNextRecordStep, nextRecordStepIsImmediate);
            useReferencePoseForNextRecordStep = false;
            updateReferencePoseForNextRecordStep = false;
            nextRecordStepIsImmediate = false;
        }
        public void RecordChanges(bool preUpdateReferencePose, bool useReferencePose, bool updateReferencePose, bool immediate)
        {

            if (preUpdateReferencePose) RefreshFlaggedReferencePoses();

            if (!IsPlayingPreview && CanRecord)
            {

                var activeObj = ActiveAnimatable;
                if (activeObj == null) return;

                _tempTransforms.Clear();
                foreach (var pair in recordingStates)
                    if (pair.Key != null)
                    {
                        var state = pair.Value;

                        if (state.recordImmunityDelay > 0)
                        {
                            state.CheckAndApplyChanges();
                            state.recordImmunityDelay--;
                            state.frameDelay = 0;
                            continue;
                        }

                        if (runtimeEditor.IsDraggingGizmo)
                        {
                            if (IsSelected(pair.Key))
                            {
                                state.CheckAndApplyChanges();
                                state.frameDelay = 0;
                                continue;
                            }
                        }

                        if (state.CheckAndApplyChanges())
                        {
                            if (immediate)
                            {
                                state.frameDelay = 0;
                                _tempTransforms.Add(pair.Key);
                            }
                            else
                            {
                                state.frameDelay = recordFrameDelay;
                            }
                        }
                        else
                        {
                            if (state.frameDelay > 0)
                            {
                                state.frameDelay--;
                                if (state.frameDelay <= 0) _tempTransforms.Add(pair.Key);
                            }
                        }
                    }
                if (_tempTransforms.Count > 0)
                {
                    BeginNewAnimationEditRecord(); 
                    RecordPose(_tempTransforms, useReferencePose/*true*/, updateReferencePose, true/*CurrentSource.GetOrCreateRawData().GetClosestKeyframeTime()*//*false*/, false); // using reference pose breaks with ik. only use reference pose when altering with transform gizmo
                    CommitAnimationEditRecord();
                }
                _tempTransforms.Clear();
            }
        }

        public void PlayOnce()
        {
            var activeAnim = CurrentSource;
            if (activeAnim != null) PlaybackPosition = activeAnim.PlaybackPosition;

            Play(false, PlaybackPosition);
        }
        public void PlayLooped() 
        {
            var activeAnim = CurrentSource;
            if (activeAnim != null) PlaybackPosition = activeAnim.PlaybackPosition;  

            Play(true, PlaybackPosition); 
        }
        private readonly List<SourceCollection> toCompile = new List<SourceCollection>();
        protected void CompileSourcesForPlayback(CompilationDelegate OnComplete = null, CompilationDelegate OnFail = null, CompilationDelegate OnBusy = null)
        {
            if (IsCompiling || IsPlayingPreview) 
            {
                OnBusy?.Invoke();
                return;
            }

            toCompile.Clear();
            if (currentSession.importedObjects != null)
            {
                var activeObj = currentSession.ActiveObject;
                if (activeObj != null) activeObj.SetVisibility(this, true, activeObj.IsLocked, false);
                switch (currentSession.playbackMode)
                {
                    case PlayMode.All:
                        foreach (var obj in currentSession.importedObjects)
                        {
                            if (obj == null || !obj.Visible || obj.animationBank == null) continue;
                            if (obj.compilationList == null) obj.compilationList = new List<AnimationSource>();
                            obj.compilationList.Clear();
                            SourceCollection collection = new SourceCollection() { name = obj.displayName, sources = obj.compilationList };
                            foreach (var anim in obj.animationBank)
                            {
                                if (anim == null || !anim.Visible) continue;
                                anim.previewAnimator = obj.animator;
                                obj.compilationList.Add(anim);
                            }
                            if (obj.compilationList.Count > 0) toCompile.Add(collection);
                        }
                        break;
                    case PlayMode.Last_Edited:
                        foreach (var obj in currentSession.importedObjects)
                        {
                            if (obj == null || !obj.Visible || obj.animationBank == null) continue;
                            if (obj.compilationList == null) obj.compilationList = new List<AnimationSource>();
                            obj.compilationList.Clear();
                            SourceCollection collection = new SourceCollection() { name = obj.displayName, sources = obj.compilationList };
                            if (obj.editIndex >= 0 && obj.editIndex < obj.animationBank.Count) 
                            {
                                var anim = obj.animationBank[obj.editIndex];
                                if (anim == null || (!anim.Visible && obj != activeObj)) continue;
                                anim.previewAnimator = obj.animator;
                                obj.compilationList.Add(anim);
                            }
                            if (obj.compilationList.Count > 0) toCompile.Add(collection);
                        }
                        break;
                    case PlayMode.Active_All:
                        if (activeObj != null && activeObj.animationBank != null)
                        {
                            if (activeObj.compilationList == null) activeObj.compilationList = new List<AnimationSource>();
                            activeObj.compilationList.Clear();
                            SourceCollection collection = new SourceCollection() { name = activeObj.displayName, sources = activeObj.compilationList };
                            foreach (var anim in activeObj.animationBank)
                            {
                                if (anim == null || !anim.Visible) continue;
                                anim.previewAnimator = activeObj.animator;
                                activeObj.compilationList.Add(anim);
                            }
                            if (activeObj.compilationList.Count > 0) toCompile.Add(collection);
                        }
                        break;
                    case PlayMode.Active_Only:
                        if (activeObj != null && activeObj.animationBank != null)
                        {
                            if (activeObj.compilationList == null) activeObj.compilationList = new List<AnimationSource>();
                            activeObj.compilationList.Clear();
                            SourceCollection collection = new SourceCollection() { name = activeObj.displayName, sources = activeObj.compilationList };
                            if (activeObj.editIndex >= 0 && activeObj.editIndex < activeObj.animationBank.Count) 
                            {
                                var anim = activeObj.animationBank[activeObj.editIndex];
                                anim.previewAnimator = activeObj.animator;
                                activeObj.compilationList.Add(anim); 
                            }
                            if (activeObj.compilationList.Count > 0) toCompile.Add(collection);
                        }
                        break;
                }
            }

            if (CompileAll(toCompile, null, false, OnComplete, OnFail)) 
            {
                foreach (var collection in toCompile)
                {
                    foreach (var anim in collection.sources)
                    {
                        if (useTimeCurve) anim.RestoreCompiledTimeCurve(); else anim.RemoveCompiledTimeCurve();  
                    }
                }
            } 
            else 
            {
                OnBusy?.Invoke();
            }
        }
        private void ArrangePreviewLayers()
        {
            if (currentSession != null && currentSession.importedObjects != null)
            {
                void ArrangeActiveSourceForObject(ImportedAnimatable obj, bool useRestPoseAsBase = true)
                {
                    if (obj == null || !obj.Visible || obj.animator == null) return;

                    obj.RebuildControllerIfNull();
                    obj.animator.ResetIKControllers();

                    var source = obj.CurrentSource;
                    if (source != null && source.previewLayer != null) 
                    { 
                        source.previewLayer.IsAdditive = useRestPoseAsBase;
                        source.previewLayer.mix = source.GetMix(); 
                    }

                    obj.RemoveRestPoseAnimationFromAnimator();
                    //if (useRestPoseAsBase) // nvm still useful for non additive blending
                    //{
                        obj.AddRestPoseAnimationToAnimator();
                        var rpLayer = obj.GetRestPoseAnimationLayer(); 
                        if (rpLayer != null)
                        {
                            rpLayer.IsAdditive = false;
                            rpLayer.mix = 1;
                            rpLayer.MoveNoRemap(0); // Make the rest pose base layer the first layer to get evaluated in the animation player.
                        }
                        else
                        {
                            obj.animator.RecalculateLayerIndicesNoRemap();
                        }
                    //}   
                }
                void ArrangeAllSourcesForObject(ImportedAnimatable obj)
                {
                    if (obj == null || !obj.Visible || obj.animator == null) return;

                    obj.RebuildControllerIfNull();
                    obj.animator.ResetIKControllers();

                    if (obj.animationBank != null)
                    {
                        for (int a = 0; a < obj.animationBank.Count; a++)
                        {
                            var source = obj.animationBank[a];
                            if (source == null || source.previewLayer == null) continue; 
                            source.previewLayer.IsAdditive = true;
                            source.previewLayer.mix = source.GetMix();
                            source.previewLayer.MoveNoRemap(a, false); // Make the preview layer arrangement match the arrangement of the ui list in the editor. Animations placed lower in the ui list are evaluated later, and are arranged deeper into the .
                        }
                    } 
                    
                    obj.RemoveRestPoseAnimationFromAnimator();
                    obj.AddRestPoseAnimationToAnimator();
                    var rpLayer = obj.GetRestPoseAnimationLayer();
                    if (rpLayer != null)
                    {
                        rpLayer.IsAdditive = false;
                        rpLayer.mix = 1;
                        rpLayer.MoveNoRemap(0, true); // Make the rest pose base layer the first layer to get evaluated in the animation player. Also recalculates layer indices after.
                    }
                    else
                    {
                        obj.animator.RecalculateLayerIndicesNoRemap();
                    }
                }

                switch (currentSession.playbackMode)
                {
                    case PlayMode.Last_Edited:
                        foreach (var obj in currentSession.importedObjects) ArrangeActiveSourceForObject(obj);
                        break;
                    case PlayMode.All:
                        foreach (var obj in currentSession.importedObjects) ArrangeAllSourcesForObject(obj);              
                        break;
                    case PlayMode.Active_Only:
                        ArrangeActiveSourceForObject(currentSession.ActiveObject, false); // play the animation without additive blending
                        //ArrangeActiveSourceForObject(currentSession.ActiveObject);
                        break;
                    case PlayMode.Active_All:
                        ArrangeAllSourcesForObject(currentSession.ActiveObject);
                        break;
                }
            }
        }

        private float prePlayPlaybackPosition;
        public void PlayDefault() => Play(IsLooping, -1);
        public virtual void Play(bool loop=false, float startPos=-1)
        {
            if (currentSession == null || IsPlayingPreview) return;

            prePlayPlaybackPosition = PlaybackPosition; 
            
            void Begin()
            {
                StopEditingCurve(); 

                var activeObj = ActiveAnimatable;
                if (activeObj != null && !activeObj.Visible) activeObj.SetVisibility(this, true, activeObj.IsLocked, false);

                RenderingControl.SetRenderAnimationBones(false);
                IgnorePreviewObjects(); 

                ArrangePreviewLayers();
                //if (CurrentSource != null) this.testAnimation = CurrentSource.CompiledAnimation; // TODO: REMOVE
                if (startPos >= 0) PlaybackPosition = startPos;
                isPlaying = true;
                isSnapshot = false;
                this.loop = loop;

                if (playButton != null) playButton.SetActive(false);
                if (pauseButton != null) pauseButton.SetActive(true);
                if (stopButton != null) stopButton.SetActive(true);
            }
            void Fail()
            {
                swole.LogWarning("Unable to initiate playback due to failed compilation.");
            }

            CompileSourcesForPlayback(Begin, Fail, () => { swole.LogWarning("Cannot start a new compilation job: compiler is busy or the editor is in playback mode."); });
        }

        private float playSnapshotEndTime;
        private int playSnapshotEndFrame = -1;
        public virtual void PlaySnapshotUnclamped(float time) => PlaySnapshot(time, false, 0.3f, true);
        public virtual void PlaySnapshotUnclamped(float time, float endDelay) => PlaySnapshot(time, false, endDelay, true);
        public virtual void PlaySnapshotUnclamped(float time, float endDelay, bool undoable) => PlaySnapshot(time, false, endDelay, undoable);
        public virtual void PlaySnapshot(float time, bool clampTime = true, float endDelay = 0.3f, bool undoable = true)
        {
            if (currentSession == null || IsPlayingEntirety) return;

            playSnapshotEndTime = endDelay;
            int frame = Time.frameCount;
            playSnapshotEndFrame = frame;

            if (!IsPlayingPreview) prePlayPlaybackPosition = PlaybackPosition; 
             
            void Playback()
            {
                try
                {
                    PlaybackPosition = time;
                    isPlaying = true;
                    isSnapshot = true;
                    PlayStep(time, 0, true);
                    PlayStepLate();
                    
                    IEnumerator WaitToEnd()
                    {
                        while (playSnapshotEndTime > 0)
                        {
                            if (playSnapshotEndFrame != frame) yield break;

                            yield return null;
                            playSnapshotEndTime -= Time.deltaTime;
                        }

                        RefreshIKControllerActivation(true);
                        ForceApplyTransformStateChanges(3);
                        IEnumerator RefreshReferencePoses()
                        {
                            RefreshIKControllerActivation(true);
                            yield return null;
                            RefreshIKControllerActivation(true);
                            yield return new WaitForEndOfFrame();
                            ForceApplyTransformStateChanges(2);
                            if (PlaybackPosition == time)
                            {
                                SetReferencePoseFlags();
                                RefreshFlaggedReferencePoses();
                            }
                            isPlaying = false;
                            isSnapshot = false;
                            RefreshIKControllerActivation(true);

                            yield return null;

                            if (undoable) RecordRevertibleAction(new UndoableSetPlaybackPosition(this, currentSession.activeObjectIndex, ActiveAnimatable.editIndex, prePlayPlaybackPosition, PlaybackPosition));
                        }
                        StartCoroutine(RefreshReferencePoses());
                    }

                    if (playSnapshotEndTime > 0) StartCoroutine(WaitToEnd()); else WaitToEnd(); 
                } 
                catch(Exception ex)
                {
                    swole.LogError(ex);
                }
            }
            void Begin()
            {
                try
                {
                    var activeObj = ActiveAnimatable;
                    if (activeObj != null && !activeObj.Visible) activeObj.SetVisibility(this, true, activeObj.IsLocked, false);

                    var activeState = ActivePreviewState;
                    if (activeState != null)
                    {
                        if (clampTime) time = Mathf.Clamp(time, 0, activeState.GetEstimatedDuration() - Mathf.Epsilon); // Try to keep time within the active animation's timeline.
                    }

                    ArrangePreviewLayers();

                    Playback();
                }
                catch (Exception e)
                {
                    swole.LogError(e);
                }
            }
            void Fail()
            {
                swole.LogWarning("Unable to initiate playback due to failed compilation.");
            }

            if (IsPlayingPreview)
            {
                Playback(); 
            }
            else
            {
                CompileSourcesForPlayback(Begin, Fail, () => { swole.LogWarning("Cannot start a new compilation job: compiler is busy or the editor is in playback mode."); });
            }
        }

        protected float CurrentFrameStep
        {
            get
            {
                var source = CurrentSource;
                if (source == null || source.rawAnimation == null) return 0;

                return 1f / source.rawAnimation.framesPerSecond;
            }
        }
        public float CurrentLength
        {
            get
            {
                if (timelineWindow != null) return timelineWindow.Length;

                var source = CurrentSource;
                if (source == null || source.rawAnimation == null) return 0;

                return source.timelineLength;
            }
        }
        public void SkipToFirstFrame()
        {
            float targetTime = 0;

            if (keyframeInstances.Count > 0)
            {
                TimelineKeyframe firstFrame = null;
                int minPos = int.MaxValue;
                foreach(var pair in keyframeInstances) if (pair.Value != null && pair.Key < minPos)
                    {
                        minPos = pair.Key;
                        firstFrame = pair.Value;
                    }
                if (firstFrame != null) 
                { 
                    targetTime = minPos * CurrentFrameStep;
                    if (timelineWindow != null) targetTime = timelineWindow.GetTimeFromNormalizedPosition(timelineWindow.GetVisibleTimelineNormalizedFramePosition(targetTime));
                }
            }

            if (isPlaying)
            {
                PlaybackPosition = targetTime;
            } 
            else
            {
                PlaySnapshot(targetTime); 
            }
        }
        public void SkipToFinalFrame()
        {
            float targetTime = CurrentLength;
            float frameStep = CurrentFrameStep;
            if (frameStep > 0) targetTime = Mathf.Floor(CurrentLength / frameStep) * frameStep;

            if (keyframeInstances.Count > 0)
            {
                TimelineKeyframe firstFrame = null;
                int maxPos = int.MinValue;
                foreach (var pair in keyframeInstances) if (pair.Value != null && pair.Key > maxPos)
                    {
                        maxPos = pair.Key;
                        firstFrame = pair.Value;
                    }
                if (firstFrame != null)
                {
                    targetTime = maxPos * CurrentFrameStep;
                    if (timelineWindow != null) targetTime = timelineWindow.GetTimeFromNormalizedPosition(timelineWindow.GetVisibleTimelineNormalizedFramePosition(targetTime));
                }
            }

            if (isPlaying)
            {
                PlaybackPosition = targetTime;
            }
            else
            {
                PlaySnapshot(targetTime);
            }
        }
        public void SkipToNextFrame()
        {
            float frameStep = CurrentFrameStep;
            if (frameStep <= 0) return;

            float targetTime = PlaybackPosition;
            if (keyframeInstances.Count > 0)
            {
                int currentTimelinePosition = timelineWindow.CalculateFrameAtTimelinePosition((decimal)PlaybackPosition); //Mathf.FloorToInt((PlaybackPosition + (frameStep * 0.1f)) / frameStep);
                int nextTimelinePosition = int.MaxValue;

                bool flag = false;
                foreach (var pair in keyframeInstances) if (pair.Value != null && pair.Key > currentTimelinePosition && pair.Key < nextTimelinePosition)
                    {
                        nextTimelinePosition = pair.Key;
                        flag = true;
                    }
                if (flag)
                {
                    targetTime = nextTimelinePosition * frameStep;
                    if (timelineWindow != null) targetTime = timelineWindow.GetTimeFromNormalizedPosition(timelineWindow.GetVisibleTimelineNormalizedFramePosition(targetTime)); 
                }
            }

            if (isPlaying)
            {
                PlaybackPosition = targetTime;
            }
            else
            {
                PlaySnapshot(targetTime);
            }
        }
        public void SkipToPreviousFrame()
        {
            float frameStep = CurrentFrameStep;
            if (frameStep <= 0) return;

            float targetTime = PlaybackPosition;
            if (keyframeInstances.Count > 0)
            {
                int currentTimelinePosition = timelineWindow.CalculateFrameAtTimelinePosition((decimal)PlaybackPosition); //Mathf.FloorToInt((PlaybackPosition - (frameStep * 0.1f)) / frameStep); 
                int prevTimelinePosition = int.MinValue;

                bool flag = false;
                foreach (var pair in keyframeInstances) if (pair.Value != null && pair.Key < currentTimelinePosition && pair.Key > prevTimelinePosition)
                    {
                        prevTimelinePosition = pair.Key;
                        flag = true;
                    }
                if (flag)
                {
                    targetTime = prevTimelinePosition * frameStep;
                    if (timelineWindow != null) targetTime = timelineWindow.GetTimeFromNormalizedPosition(timelineWindow.GetVisibleTimelineNormalizedFramePosition(targetTime));
                }
            }

            if (isPlaying)
            {
                PlaybackPosition = targetTime;
            }
            else
            {
                PlaySnapshot(targetTime);
            }
        }

        public virtual void SetReferencePoseFlags()
        {
            if (currentSession != null && currentSession.importedObjects != null)
            {
                switch (currentSession.playbackMode)
                {
                    case PlayMode.Last_Edited:
                    case PlayMode.All:
                        foreach (var obj in currentSession.importedObjects)
                        {
                            if (obj == null || !obj.Visible) continue;
                            obj.setNextPoseAsReference = true;
                        }
                        break;
                    case PlayMode.Active_Only:
                    case PlayMode.Active_All:
                        var activeObj = currentSession.ActiveObject;
                        if (activeObj != null) activeObj.setNextPoseAsReference = true;
                        break;

                }
            }
        }

        public void Pause() => Pause(true);
        public virtual void Pause(bool undoable)
        {
            if (!isPlaying) return;
            RenderingControl.SetRenderAnimationBones(true);
            StopIgnoringPreviewObjects();

            isPlaying = false;
            if (playButton != null) playButton.SetActive(true);
            if (pauseButton != null) pauseButton.SetActive(false);
            if (stopButton != null) stopButton.SetActive(false);

            foreach(var obj in currentSession.importedObjects)
            {
                if (obj == null) continue;
                obj.DisablePlaybackOnlyDevices();

                if (obj.animationBank == null) continue;
                foreach (var source in obj.animationBank)
                {
                    if (source == null) continue;
                    PauseAudioSyncImports(source);  
                }
            }
            var activeObj = currentSession.ActiveObject; 
            switch (currentSession.playbackMode) // Makes sure that the paused pose does not include any additive playback only effects
            {
                case PlayMode.Last_Edited:
                case PlayMode.All:
                    foreach (var obj in currentSession.importedObjects)
                    {
                        if (obj == null || !obj.Visible) continue;

                        // reset playback
                        if (obj.animator != null) obj.animator.UpdateStep(0);
                        obj.setNextPoseAsReference = true;
                    }
                    break;
                case PlayMode.Active_Only:
                case PlayMode.Active_All:
                    if (activeObj != null)
                    {
                        // reset playback
                        if (activeObj.animator != null) activeObj.animator.UpdateStep(0);
                        activeObj.setNextPoseAsReference = true; 
                    }
                    break;
            }

            //SetReferencePoseFlags();
            RefreshIKControllerActivation();

            if (undoable) RecordRevertibleAction(new UndoableSetPlaybackPosition(this, currentSession.activeObjectIndex, ActiveAnimatable.editIndex, prePlayPlaybackPosition, PlaybackPosition));
        }
        public virtual void StopAndReset()
        {
            PlaybackPosition = 0;
            Stop();
        }
        public void Stop() => Stop(true);
        public virtual void Stop(bool undoable)
        {
            var activeObj = currentSession.ActiveObject;
            switch (currentSession.playbackMode)
            {
                case PlayMode.Last_Edited:
                    foreach (var obj in currentSession.importedObjects)
                    {
                        if (obj == null || obj.IsLocked || !obj.Visible) continue;

                        var source = obj.CurrentSource;
                        if (source == null || source.IsLocked) continue;
                        var state = source.PreviewState;
                        if (state == null) continue;
                        state.SetNormalizedTime(0);

                        // reset playback
                        //if (obj.animator != null) obj.animator.UpdateStep(0);
                        //obj.setNextPoseAsReference = true;

                        StopAudioSyncImports(source);
                    }
                    break;
                case PlayMode.All:
                    foreach (var obj in currentSession.importedObjects)
                    {
                        if (obj == null || obj.IsLocked || !obj.Visible || obj.animationBank == null) continue;
                        foreach (var source in obj.animationBank)
                        {
                            if (source == null || source.IsLocked) continue;
                            var state = source.PreviewState;
                            if (state == null) continue;
                            state.SetNormalizedTime(0);

                            StopAudioSyncImports(source);
                        }

                        // reset playback
                        //if (obj.animator != null) obj.animator.UpdateStep(0);
                        //obj.setNextPoseAsReference = true;
                    }
                    break;
                case PlayMode.Active_Only:
                    if (activeObj != null && !activeObj.IsLocked)
                    {
                        var source = activeObj.CurrentSource;
                        if (source != null && !source.IsLocked)
                        {
                            var state = source.PreviewState;
                            if (state != null)
                            {
                                state.SetNormalizedTime(0);

                                // reset playback
                                //if (activeObj.animator != null) activeObj.animator.UpdateStep(0);
                                //activeObj.setNextPoseAsReference = true;
                            }

                            StopAudioSyncImports(source);
                        }
                    }
                    break;
                case PlayMode.Active_All:
                    if (activeObj != null && activeObj.animationBank != null && !activeObj.IsLocked)
                    {
                        foreach (var source in activeObj.animationBank)
                        {
                            if (source == null || source.IsLocked) continue;
                            var state = source.PreviewState;
                            if (state == null) continue;
                            state.SetNormalizedTime(0);

                            StopAudioSyncImports(source);
                        }

                        // reset playback
                        //if (activeObj.animator != null) activeObj.animator.UpdateStep(0);
                        //activeObj.setNextPoseAsReference = true;
                    }
                    break;

            }

            Pause(undoable); 
        }

        private bool isCompiling;
        public bool IsCompiling => isCompiling;
        private bool cancelCompilation;
        public void CancelCompilation()
        {
            if (!isCompiling) return;
            cancelCompilation = true;
            if (compilationWindow != null) compilationWindow.gameObject.SetActive(false);
        }
        public struct SourceCollection
        {
            public string name;
            public ICollection<AnimationSource> sources;
        }
        public delegate void CompilationDelegate();
        public bool CompileCollection(SourceCollection collection, CompilationDelegate callback = null, bool force = false, bool recompile = false, CompilationDelegate onComplete = null, CompilationDelegate onCancel = null, bool verbose = false) => CompileCollection(collection.name, collection.sources, callback, force, recompile, onComplete, onCancel, verbose);
        public bool CompileCollection(string collectionName, ICollection<AnimationSource> sources, CompilationDelegate callback = null, bool force = false, bool recompile = false, CompilationDelegate onComplete = null, CompilationDelegate onCancel = null, bool verbose = false) => Compile(sources, $"COMPILING ANIMATIONS FOR {collectionName}", callback, force, recompile, onComplete, onCancel, verbose);
        public bool Compile(ICollection<AnimationSource> sources, string message = null, CompilationDelegate callback = null, bool force = false, bool recompile = false, CompilationDelegate onComplete = null, CompilationDelegate onCancel = null, bool verbose = false)
        {
            if (IsPlayingPreview || (isCompiling && !force) || sources == null) return false;

            if (sources.Count <= 0)
            {
                onComplete?.Invoke();
                callback?.Invoke();
                return true;
            }

            isCompiling = true;
            cancelCompilation = false;

            UIProgressBar progressBar = null;
            if (compilationWindow != null) 
            {
                compilationWindow.gameObject.SetActive(true);

                progressBar = compilationWindow.GetComponentInChildren<UIProgressBar>(true);
                if (progressBar != null) progressBar.SetProgress(0);

                var info = compilationWindow.FindDeepChildLiberal("Info");
                if (info != null) CustomEditorUtils.SetComponentText(info, message == null ? "COMPILING ANIMATIONS" : message);

                var cancel = compilationWindow.FindDeepChildLiberal("Cancel");
                if (cancel != null) CustomEditorUtils.SetButtonOnClickAction(cancel, CancelCompilation);
            }
            
            IEnumerator Compilation()
            {
                int i = 0;
                foreach (var source in sources)
                {
                    if (cancelCompilation) 
                    { 
                        try
                        {
                            onCancel?.Invoke();
                        } 
                        catch (Exception e)
                        {
                            swole.LogError(e);
                        }
                        break; 
                    }
                    i++;
                    try
                    {
                        try
                        {
                            if (progressBar != null) progressBar.SetProgress(i / (float)sources.Count);
                        }
                        catch (Exception e)
                        {
                            swole.LogError(e);
                        }

                        if (source == null || (source.IsCompiled && !recompile)) continue;
                        source.Compile();
                    }
                    catch (Exception e)
                    {
                        swole.LogError($"Encountered error while compiling '{source.DisplayName}'");
                        swole.LogError(e);
                    }
                    yield return null;
                }

                isCompiling = false;
                if (compilationWindow != null) compilationWindow.gameObject.SetActive(false);

                try
                {
                    if (i >= sources.Count) onComplete?.Invoke();
                }
                catch (Exception e)
                {
                    swole.LogError(e);
                }
                try
                {
                    callback?.Invoke();
                }
                catch (Exception e)
                {
                    swole.LogError(e);
                }

                if (verbose) swole.Log($"Finished compilation task [{i}/{sources.Count} SOURCES COMPILED]");
            } 

            StartCoroutine(Compilation());
            return true;
        }
        public bool CompileAll(ICollection<SourceCollection> collections, CompilationDelegate callback = null, bool recompile = false, CompilationDelegate onComplete = null, CompilationDelegate onCancel = null, bool verbose = false)
        {
            if (IsPlayingPreview || isCompiling || collections == null) return false;

            if (collections.Count <= 0)
            {
                onComplete?.Invoke();
                callback?.Invoke();
                return true;
            }

            isCompiling = true;
            cancelCompilation = false;
            bool pauseToken = false;

            IEnumerator Compilation()
            {
                int i = 0;
                foreach(var collection in collections)
                {
                    if (cancelCompilation)
                    {
                        try
                        {
                            onCancel?.Invoke();
                        }
                        catch (Exception e)
                        {
                            swole.LogError(e.Message);
                        }
                        break;
                    }
                    i++;
                    if (collection.sources == null) continue;

                    pauseToken = true; 
                    if (!Compile(collection.sources, $"COMPILING {collection.name} [{i}/{collections.Count} TASKS]", () =>
                    {
                        pauseToken = false;
                        isCompiling = true;
                    }, true, recompile)) pauseToken = false;
                    while (pauseToken) 
                    {
                        if (cancelCompilation)
                        {
                            try
                            {
                                onCancel?.Invoke();
                            }
                            catch (Exception e)
                            {
                                swole.LogError(e);
                            }
                            break;
                        }
                        yield return null; 
                    }
                } 

                isCompiling = false;
                if (compilationWindow != null) compilationWindow.gameObject.SetActive(false);

                try
                {
                    if (verbose) swole.Log($"Finished multi-compile [{i}/{collections.Count} TASKS COMPLETED]");
                    if (i >= collections.Count) onComplete?.Invoke();
                    callback?.Invoke();
                } 
                catch(Exception e)
                {
                    swole.LogError(e);
                }
            }
             
            StartCoroutine(Compilation());
            return true;
        }

        private readonly List<int> visibleSources = new List<int>();
        protected virtual void PlayStep(float previousPlaybackPosition, float deltaTime, bool disablePlaybackOnlyDevices = false)
        {
            if (IsCompiling || currentSession == null) return;

            var activeAnimatable = ActiveAnimatable;
            switch (currentSession.playbackMode)
            {
                case PlayMode.All: // Playback all visible animatables and their visible animation sources
                    if (currentSession.importedObjects != null)
                    {
                        foreach (var obj in currentSession.importedObjects)
                        {
                            if (obj == null || !obj.Visible || obj.animator == null || obj.animationBank == null) continue;
                            if (disablePlaybackOnlyDevices) obj.DisablePlaybackOnlyDevices(); else obj.EnablePlaybackOnlyDevices();
                            AnimationSource startSource = obj.CurrentSource;
                            foreach (var source in obj.animationBank)
                            {
                                if (source == null) continue;
                                if (source.Visible)
                                {
                                    if (source.previewLayer != null) source.previewLayer.SetActive(true);
                                }
                                else
                                {
                                    if (source.previewLayer != null) source.previewLayer.SetActive(false);  
                                    continue;
                                }
                                var sourceState = source.PreviewState;
                                if (sourceState == null) continue;

                                var playPos = PlaybackPosition;
                                if (obj.IsLocked || source.IsLocked) playPos = source.PlaybackPosition;

                                PlayAudioSyncImports(source, previousPlaybackPosition, playPos, deltaTime);
                                sourceState.SetTime(playPos);
                                if (obj == activeAnimatable) source.PlaybackPosition = playPos;
                                if (startSource == null) startSource = source; 
                            }

                            obj.animator.UpdateStep(0); 
                        }
                    }
                    break;
                case PlayMode.Last_Edited:  // Playback all visible animatables and their last edited animation source
                    if (currentSession.importedObjects != null)
                    {
                        foreach (var obj in currentSession.importedObjects)
                        {
                            if (obj == null || !obj.Visible || obj.animator == null || obj.animationBank == null) continue;
                            if (disablePlaybackOnlyDevices) obj.DisablePlaybackOnlyDevices(); else obj.EnablePlaybackOnlyDevices();

                            visibleSources.Clear();

                            for (int i = 0; i < obj.animationBank.Count; i++)
                            {
                                var source = obj.animationBank[i];
                                if (source == null || !source.Visible) continue;
                                if (i != obj.editIndex)
                                {
                                    if (source.previewLayer != null)
                                    {
                                        source.previewLayer.SetActive(false); // Temporarily disable the layer since it's not the one being edited
                                        visibleSources.Add(i);
                                    }
                                    continue;
                                }
                                else
                                {
                                    if (source.previewLayer != null) source.previewLayer.SetActive(true);
                                }
                                var sourceState = source.PreviewState;
                                if (sourceState == null) continue;

                                var playPos = PlaybackPosition;
                                if (obj.IsLocked || source.IsLocked) playPos = source.PlaybackPosition;

                                PlayAudioSyncImports(source, previousPlaybackPosition, playPos, deltaTime);
                                sourceState.SetTime(playPos);
                                if (obj == activeAnimatable) source.PlaybackPosition = playPos;
                            }

                            obj.animator.UpdateStep(0);

                            foreach (int index in visibleSources) obj.animationBank[index].previewLayer.SetActive(true); // Re-enable the layers that were temporarily disabled                            
                        }
                    }
                    break;
                case PlayMode.Active_All:  // Playback the active animatable and its visible animation sources
                    if (activeAnimatable != null && activeAnimatable.animator != null && activeAnimatable.animationBank != null)
                    {
                        if (disablePlaybackOnlyDevices) activeAnimatable.DisablePlaybackOnlyDevices(); else activeAnimatable.EnablePlaybackOnlyDevices();
                        AnimationSource startSource = activeAnimatable.CurrentSource; 
                        foreach (var source in activeAnimatable.animationBank)
                        {
                            if (source == null) continue;
                            if (source.Visible)
                            {
                                if (source.previewLayer != null) source.previewLayer.SetActive(true);
                            } 
                            else
                            {
                                if (source.previewLayer != null) source.previewLayer.SetActive(false);
                                continue;
                            }
                            var sourceState = source.PreviewState;
                            if (sourceState == null) continue;

                            var playPos = PlaybackPosition;
                            if (activeAnimatable.IsLocked || source.IsLocked) playPos = source.PlaybackPosition;

                            PlayAudioSyncImports(source, previousPlaybackPosition, playPos, deltaTime);
                            source.PlaybackPosition = playPos;
                            sourceState.SetTime(source.PlaybackPosition);
                            if (startSource == null) startSource = source;
                        }

                        activeAnimatable.animator.UpdateStep(0);
                    }
                    break;
                case PlayMode.Active_Only:  // Playback the active animatable and its last edited animation source
                    if (activeAnimatable != null && activeAnimatable.animator != null && activeAnimatable.animationBank != null)
                    {
                        if (disablePlaybackOnlyDevices) activeAnimatable.DisablePlaybackOnlyDevices(); else activeAnimatable.EnablePlaybackOnlyDevices();
                        visibleSources.Clear();

                        for (int i = 0; i < activeAnimatable.animationBank.Count; i++)
                        {
                            var source = activeAnimatable.animationBank[i];
                            if (source == null) continue; 
                            if (i != activeAnimatable.editIndex)
                            {
                                if (source.previewLayer != null)
                                {
                                    source.previewLayer.SetActive(false); // Temporarily disable the layer since it's not the one being edited
                                    if (source.Visible) visibleSources.Add(i);
                                }
                                continue;
                            } 
                            else
                            {
                                if (source.previewLayer != null) source.previewLayer.SetActive(true);                               
                            }
                            var sourceState = source.PreviewState;
                            if (sourceState == null) continue;

                            var playPos = PlaybackPosition;
                            if (activeAnimatable.IsLocked || source.IsLocked) playPos = source.PlaybackPosition;

                            PlayAudioSyncImports(source, previousPlaybackPosition, playPos, deltaTime);
                            source.PlaybackPosition = playPos;
                            sourceState.SetTime(source.PlaybackPosition); 
                        }

                        activeAnimatable.animator.UpdateStep(0);

                        foreach (int index in visibleSources) activeAnimatable.animationBank[index].previewLayer.SetActive(true); // Re-enable the layers that were temporarily disabled
                    }
                    break;
            }
        }
        public virtual void Step()
        {
            if (IsCompiling) return;

            InputStep();

            if (IsPlayingPreview)
            {
                if (!isSnapshot)
                {
                    if (currentSession == null)
                    {
                        Pause();
                    }
                    else
                    {
                        var state = ActivePreviewState;
                        if (loop && state != null)
                        {
                            var length = state.GetEstimatedDuration();
                            if (length > 0)
                            {
                                if (playbackSpeed >= 0)
                                {
                                    while (playbackPosition >= length)
                                    {
                                        playbackPosition -= length;
                                    }
                                }
                                else
                                {
                                    while (playbackPosition <= 0)
                                    {
                                        playbackPosition += length;
                                    }
                                }
                            }
                        }

                        float scaledDeltaTime = Time.deltaTime * playbackSpeed;
                        float prevPlaybackPos = PlaybackPosition;
                        PlaybackPosition = prevPlaybackPos + scaledDeltaTime;

                        PlayStep(prevPlaybackPos, scaledDeltaTime); 
                    }
                }
            } 
            else
            {
                EditStep();
            }
        } 
        protected virtual void EditStep()
        {
        }
        protected readonly List<Transform> tempTransforms = new List<Transform>();
        protected virtual void RecordPose(List<Transform> affectedTransforms, bool useReferencePose, bool updateReferencePose, bool updateRecordingStates = true, bool createFromPreviousKey = true, bool onlyRecordChangedData = true, bool undoable = true) => RecordPose(CurrentSource, affectedTransforms, useReferencePose, updateReferencePose, updateRecordingStates, createFromPreviousKey, onlyRecordChangedData, undoable);
        protected virtual void RecordPose(AnimationSource source, List<Transform> affectedTransforms, bool useReferencePose, bool updateReferencePose, bool updateRecordingStates = true, bool createFromPreviousKey = true, bool onlyRecordChangedData = true, bool undoable = true)
        {
            if (source == null) return;
            
            tempTransforms.Clear();
            foreach (var transform in affectedTransforms)
            {
                var bone = renderedBonesManager.FindPoseableBone(transform);
                if (bone == null) continue;

                //tempTransforms.Add(transform);
                tempTransforms.Add(bone.transform);
                if (updateRecordingStates && recordingStates.TryGetValue(bone.transform, out var state)) state.CheckAndApplyChanges();  
            }

            UndoableEditAnimationSourceData editRecord = null;
            if (undoable && source.rawAnimation != null)
            {
                editRecord = CurrentAnimationEditRecord;
                if (editRecord != null)
                {
                    foreach (var transform in tempTransforms) 
                    { 
                        editRecord.SetOriginalPoseTransformState(transform); 

                        if (source.rawAnimation.TryGetTransformCurves(transform.name, out _, out _, out var mainCurve, out var baseCurve))
                        {
                            if (mainCurve is TransformCurve tc) editRecord.SetOriginalTransformCurveState(tc, false);
                            if (mainCurve is TransformLinearCurve tlc) editRecord.SetOriginalTransformLinearCurveState(tlc, false);

                            if (baseCurve is TransformCurve btc) editRecord.SetOriginalTransformCurveState(btc, true);
                            if (baseCurve is TransformLinearCurve btlc) editRecord.SetOriginalTransformLinearCurveState(btlc, true); 
                        }
                    }
                }
            }

            float time = PlaybackPosition;
            if (timelineWindow != null)
            {
                decimal epsilon = 1m / AnimationTimeline.frameRate;
                //time = timelineWindow.GetTimeFromNormalizedPosition(timelineWindow.GetVisibleTimelineNormalizedFramePosition(timelineWindow.GetNonlinearTimeFromTime(time)));
                var tempTime = timelineWindow.CalculateFrameTimeAtTimelinePosition((decimal)timelineWindow.GetNonlinearTimeFromTime(time));
                time = (float)(Mathf.FloorToInt((float)(tempTime / epsilon)) * epsilon);
            }
            
            var animatable = ActiveAnimatable;
            source.InsertKeyframes(createFromPreviousKey, useReferencePose, animatable, time, (timelineWindow == null ? null : timelineWindow.CalculateFrameAtTimelinePosition), onlyRecordChangedData, tempTransforms);

            if (updateReferencePose)
            {
                animatable.setNextPoseAsReference = true; 
                RefreshFlaggedReferencePoses();
            }
            
            RefreshTimeline();

            if (undoable && editRecord != null && source.rawAnimation != null)
            {
                foreach (var transform in tempTransforms)
                {
                    editRecord.RecordPoseTransformState(transform);

                    if (source.rawAnimation.TryGetTransformCurves(transform.name, out _, out _, out var mainCurve, out var baseCurve))
                    {
                        if (mainCurve is TransformCurve tc) editRecord.RecordTransformCurveEdit(tc, false);
                        if (mainCurve is TransformLinearCurve tlc) editRecord.RecordTransformLinearCurveEdit(tlc, false);

                        if (baseCurve is TransformCurve btc) editRecord.RecordTransformCurveEdit(btc, true);
                        if (baseCurve is TransformLinearCurve btlc) editRecord.RecordTransformLinearCurveEdit(btlc, true);
                    }
                }
            } 
        }

        #region Realtime Mirroring
        private static readonly List<Transform> tempMirrorTransforms = new List<Transform>();
        private static readonly List<Transform> tempMirrorTransforms2 = new List<Transform>();
        public static void GetMirrorTransforms(Transform root, List<Transform> transforms, List<Transform> outputList, bool ignoreTransformsAlreadyPresent = false)
        {
            if (outputList == null) outputList = new List<Transform>();

            foreach (var transform in transforms)
            {
                string mirroredName = Utils.GetMirroredName(transform.name);
                if (mirroredName != transform.name)
                {
                    var mirrorTransform = root.FindDeepChild(mirroredName);
                    if (mirrorTransform != null && (!ignoreTransformsAlreadyPresent || !transforms.Contains(mirrorTransform))) outputList.Add(mirrorTransform);
                }
            }
        }
        public static void AppendMirrorTransforms(Transform root, List<Transform> transforms)
        {
            tempMirrorTransforms2.Clear();
            GetMirrorTransforms(root, transforms, tempMirrorTransforms2);

            foreach (var transform in tempMirrorTransforms2) if (!transforms.Contains(transform)) transforms.Add(transform);
        }
        public static List<Transform> MirrorTransformManipulation(Transform root, List<Transform> affectedTransforms, bool absolute, Vector3 relativeOffsetWorld, Quaternion relativeRotationWorld, Vector3 relativeScale, Vector3 gizmoWorldPosition, Quaternion gizmoWorldRotation)
        {
            tempMirrorTransforms.Clear();
            GetMirrorTransforms(root, affectedTransforms, tempMirrorTransforms, true);

            if (absolute)
            {
                AppendProxyBoneTargets(tempMirrorTransforms);
                FlipPose(null, root, tempMirrorTransforms, true, true, true, false, false, true, null, true); // Local space so mirrored bones stay attached to their own parents
            }
            else
            {
                Matrix4x4 rootL2W = Matrix4x4.identity;
                Matrix4x4 rootW2L = Matrix4x4.identity;
                Quaternion rootRot = Quaternion.identity;
                Quaternion iRootRot = Quaternion.identity; 

                if (root != null)
                {
                    rootL2W = root.localToWorldMatrix;
                    rootW2L = root.worldToLocalMatrix;
                    rootRot = root.rotation;
                    iRootRot = Quaternion.Inverse(rootRot);
                }

                //relativeOffset = gizmoWorldRotation * relativeOffset;
                relativeOffsetWorld = iRootRot * relativeOffsetWorld; 
                //relativeRotation = gizmoWorldRotation * relativeRotation;
                relativeRotationWorld = iRootRot * relativeRotationWorld;  
                Maths.MirrorPositionAndRotationX(relativeOffsetWorld, relativeRotationWorld, out relativeOffsetWorld, out relativeRotationWorld);
                relativeOffsetWorld = rootRot * relativeOffsetWorld;
                relativeRotationWorld = rootRot * relativeRotationWorld; 

                foreach (var mirrorTransform in tempMirrorTransforms)
                {
                    if (mirrorTransform == null) continue;

                    mirrorTransform.GetPositionAndRotation(out var pos, out var rot);
                    pos = pos + relativeOffsetWorld;
                    rot = relativeRotationWorld * rot;
                    mirrorTransform.SetPositionAndRotation(pos, rot); 
                    mirrorTransform.localScale = Vector3.Scale(mirrorTransform.localScale, relativeScale);   
                }
            }

            tempMirrorTransforms.AddRange(affectedTransforms);
            return tempMirrorTransforms;
        }
        #endregion

        public virtual bool IsSelected(Transform t) => IsSelected(t == null ? null : t.gameObject);
        public virtual bool IsSelected(GameObject go)
        {
            if (go == null || runtimeEditor == null) return false;

            if (runtimeEditor.IsSelected(go)) return true;

            if (MirrorMode != MirroringMode.Off)
            {
                var obj = ActiveAnimatable; 
                if (obj != null)
                {
                    string mirroredName = Utils.GetMirroredName(go.name); 
                    if (mirroredName != go.name)
                    {
                        var mirrorTransform = obj.instance.transform.FindDeepChild(mirroredName);
                        if (mirrorTransform != null) return runtimeEditor.IsSelected(mirrorTransform.gameObject); 
                    }
                }
            }

            return false;
        }

        protected virtual void BeginManipulationAction(List<Transform> affectedTransforms)
        {
            var editRecord = BeginNewAnimationEditRecord();
            if (editRecord != null)
            {
                foreach (var transform in affectedTransforms)
                {
                    if (transform != null) editRecord.SetOriginalPoseTransformState(transform);
                }
            }
        }
        protected virtual void ManipulationActionStep(List<Transform> affectedTransforms, Vector3 relativeOffsetWorld, Quaternion relativeRotationWorld, Vector3 relativeScale, Vector3 gizmoWorldPosition, Quaternion gizmoWorldRotation)
        {
            if (IsRecording) nextRecordStepDelay = 2;

            var obj = ActiveAnimatable;
            if (obj == null) return;

            if (obj.animator != null) affectedTransforms.RemoveAll(i => obj.animator.IsIKControlledBone(i) || obj.animator.IsFKControlledBone(i));  

            if (MirrorMode != MirroringMode.Off)
            {
                affectedTransforms = MirrorTransformManipulation(obj.animator == null ? (obj.instance == null ? null : obj.instance.transform) : obj.animator.RootBoneUnity, affectedTransforms, MirrorMode == MirroringMode.Absolute, relativeOffsetWorld, relativeRotationWorld, relativeScale, gizmoWorldPosition, gizmoWorldRotation);
            }

            foreach (var transform in affectedTransforms)
            { 
                if (IsTransformLocked(transform)) LockTransform(transform); // Update the transform's locked position/rotation to the manipulated one 
            } 
        }
        protected virtual void RecordManipulationAction(List<Transform> affectedTransforms, Vector3 relativeOffsetWorld, Quaternion relativeRotationWorld, Vector3 relativeScale, Vector3 gizmoWorldPosition, Quaternion gizmoWorldRotation)
        {
            var obj = ActiveAnimatable;
            if (obj == null) return;

            var editRecord = CurrentAnimationEditRecord;

            if (obj.animator != null) affectedTransforms.RemoveAll(i => obj.animator.IsIKControlledBone(i) || obj.animator.IsFKControlledBone(i));  
            if (MirrorMode != MirroringMode.Off)
            {
                tempMirrorTransforms.Clear();
                tempMirrorTransforms.AddRange(affectedTransforms);
                AppendMirrorTransforms(obj.instance == null ? null : obj.instance.transform, tempMirrorTransforms);
                affectedTransforms = tempMirrorTransforms; 
            }
            foreach(var transform in affectedTransforms)
            {
                if (transform != null)
                {
                    editRecord?.RecordPoseTransformState(transform);
                    if (IsTransformLocked(transform)) LockTransform(transform);  // Update the transform's locked position/rotation to the manipulated one 
                }
            }
            
            if (CanRecord && affectedTransforms.Count > 0) 
            {
                nextRecordStepDelay = 1;

                bool useReferencePose = obj.referencePose != null;

                RecordPose(affectedTransforms, useReferencePose, /*useReferencePose*/false, true, true, true, true);

                if (useReferencePose)
                {
                    useReferencePoseForNextRecordStep = useReferencePose; 
                    updateReferencePoseForNextRecordStep = true;
                    nextRecordStepIsImmediate = true; 
                }
            }

            CommitAnimationEditRecord();
        }

        protected List<CameraProxy> cameraProxies = new List<CameraProxy>();
        protected virtual void PlayStepLate()
        {
            if (currentSession != null)
            {
                var activeAnimatable = ActiveAnimatable;

                int nonRelativeCamera = -1;
                cameraProxies.Clear();

                switch (currentSession.playbackMode)
                {
                    case PlayMode.All:
                    case PlayMode.Last_Edited:
                        if (currentSession.importedObjects != null)
                        {
                            foreach (var obj in currentSession.importedObjects)
                            {
                                if (obj.animator == null) continue;

                                obj.animator.LateUpdateStep(Time.deltaTime);

                                if (currentSession.CameraSettings.mode == CameraMode.Game && obj.cameraProxy != null)
                                {
                                    if (nonRelativeCamera < 0 || ReferenceEquals(activeAnimatable, obj)) nonRelativeCamera = cameraProxies.Count;
                                    cameraProxies.Add(obj.cameraProxy);
                                }
                            }
                        }
                        break;
                    case PlayMode.Active_All:
                    case PlayMode.Active_Only:
                        if (activeAnimatable != null && activeAnimatable.animator != null)
                        {
                            activeAnimatable.animator.LateUpdateStep(Time.deltaTime);

                            if (currentSession.CameraSettings.mode == CameraMode.Game && activeAnimatable.cameraProxy != null)
                            {
                                nonRelativeCamera = 0;
                                cameraProxies.Add(activeAnimatable.cameraProxy);
                            }
                        }
                        break;
                }

                if (nonRelativeCamera >= 0)
                {
                    cameraProxies[nonRelativeCamera].SetTargetCamera(runtimeEditor.EditorCamera);
                    cameraProxies[nonRelativeCamera].ApplyChanges(false);
                    cameraProxies.RemoveAt(nonRelativeCamera);

                    foreach(var cam in cameraProxies)
                    {
                        cam.SetTargetCamera(runtimeEditor.EditorCamera);   
                        cam.ApplyChanges(true); 
                    }
                }
            }
        }
        public virtual void RefreshFlaggedReferencePoses(bool playbackModeBased = true)
        {
            if (currentSession != null)
            {
                bool nullify = false;
                if (playbackModeBased)
                {
                    if (currentSession.playbackMode == PlayMode.Active_Only || currentSession.playbackMode == PlayMode.Last_Edited) nullify = true;
                }
                 
                if (currentSession.importedObjects != null)
                {
                    foreach (var obj in currentSession.importedObjects)
                    {
                        try
                        {
                            if (obj == null) continue;
                            if (obj.setNextPoseAsReference)
                            {
                                if (nullify) obj.referencePose = null; else obj.SetCurrentPoseAsReference();  
                                obj.setNextPoseAsReference = false;
                            }
                        }
                        catch (Exception e)
                        {
                            swole.LogError(e.Message);
                        }
                    }
                }
            }
        }
        public virtual void LateStep()
        {
            if (IsCompiling) return;

            if (IsPlayingPreview)
            {
                if (!isSnapshot)
                {
                    var state = ActivePreviewState;
                    if (playbackSpeed == 0 || state == null)
                    {
                        Pause();
                    }
                    else
                    {
                        if (!loop)
                        {
                            if (playbackSpeed >= 0)
                            {
                                var length = state.GetEstimatedDuration();
                                if (PlaybackPosition >= length)
                                {
                                    PlaybackPosition = 0;
                                    Stop();
                                }
                            }
                            else
                            {
                                if (PlaybackPosition <= 0)
                                {
                                    PlaybackPosition = state.GetEstimatedDuration();
                                    Stop();
                                }
                            }
                        }
                    }

                    PlayStepLate();  
                }
            } 

            //RefreshFlaggedReferencePoses(); Moved to RecordChanges, so it happens after IK
        }

        #region Actions

        [Serializable]
        public class ClickableOption
        {
            public GameObject gameObject;
            public bool requireActiveAnimatable = true;
            public bool requireActiveAnimationSource = true;
            public bool requireBoneSelection = false;
            public BoolParameterlessDelegate customRequirement;

            public void Refresh(AnimationEditor editor)
            {
                if (gameObject == null || editor == null)
                {
                    if (gameObject != null) gameObject.SetActive(false); 
                    return;
                }

                var animatable = editor.ActiveAnimatable;
                if (animatable == null && (requireActiveAnimatable || requireActiveAnimationSource))
                {
                    gameObject.SetActive(false);
                    return;
                }
                var source = animatable.CurrentSource;
                if (source == null && requireActiveAnimationSource)
                {
                    gameObject.SetActive(false);
                    return;
                }
                if (requireBoneSelection && editor.SelectedBoneCount <= 0)
                {
                    gameObject.SetActive(false);
                    return;
                }

                if (customRequirement != null && !customRequirement.Invoke())
                {
                    gameObject.SetActive(false);
                    return;
                }

                gameObject.SetActive(true);  
            }
        }

        [Header("Clickables")]
        public List<ClickableOption> clickableOptions = new List<ClickableOption>();

        public struct TransformState
        {
            public Vector3 pos;
            public Quaternion rot;
            public Vector3 localScale;

            public TransformState(Transform t, bool worldSpace)
            {
                if (worldSpace)
                {
                    t.GetPositionAndRotation(out pos, out rot);
                } 
                else
                {
                    t.GetLocalPositionAndRotation(out pos, out rot);
                }
                localScale = t.localScale; 
            }

            public void Apply(Transform t, bool worldSpace)
            {
                if (worldSpace)
                {
                    t.SetPositionAndRotation(pos, rot);
                }
                else
                {
                    t.SetLocalPositionAndRotation(pos, rot);
                }
                t.localScale = localScale;
            }

            public TransformState WorldToRootSpace(Transform root) => WorldToRootSpace(root.worldToLocalMatrix, root.rotation);
            public TransformState RootToWorldSpace(Transform root) => RootToWorldSpace(root.localToWorldMatrix, root.rotation);

            public TransformState WorldToRootSpace(Matrix4x4 worldToRoot, Quaternion rootRot)
            {
                var ts = this;

                ts.pos = worldToRoot.MultiplyPoint(pos);
                ts.rot = Quaternion.Inverse(rootRot) * rot;

                return ts;
            }
            public TransformState RootToWorldSpace(Matrix4x4 rootToWorld, Quaternion rootRot)
            {
                var ts = this;

                ts.pos = rootToWorld.MultiplyPoint(pos);
                ts.rot = rootRot * rot;

                return ts;
            }

        }

        private static readonly List<GameObject> _tempGameObjects = new List<GameObject>();
        private static readonly List<Transform> _tempTransforms = new List<Transform>();
        private static readonly List<Transform> _tempTransforms2 = new List<Transform>();
        private static readonly List<Transform> _tempTransforms3 = new List<Transform>(); 
        private static readonly List<PoseableBone> _tempPoseableBones = new List<PoseableBone>();
        private static readonly Dictionary<Transform, TransformState> _tempTransformStates = new Dictionary<Transform, TransformState>();

        protected void GetAllPoseableBones(List<Transform> list, List<PoseableBone> poseableList)
        {
            if (list == null && poseableList == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return;

            foreach (var transform in animatable.animator.Bones.bones)
            {
                if (transform == null) continue;

                var bone = renderedBonesManager.FindPoseableBone(transform);
                if (bone == null) continue;

                if (list != null) list.Add(bone.transform);
                if (poseableList != null) poseableList.Add(bone);
            }
        }
        protected void GetSelectedPoseableBones(List<Transform> list, List<PoseableBone> poseableList)
        {
            if (list == null && poseableList == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return;

            _tempGameObjects.Clear();
            runtimeEditor.QueryActiveSelection(_tempGameObjects);

            foreach (var go in _tempGameObjects)
            {
                if (go == null) continue;

                var bone = renderedBonesManager.FindPoseableBone(go.transform);
                if (bone == null) continue;

                if (list != null) list.Add(bone.transform);
                if (poseableList != null) poseableList.Add(bone);
            }
        }
        protected void GetAllPoseableBonesWithKeyframes(AnimationSource source, List<Transform> list, List<PoseableBone> poseableList)
        {
            if ((list == null && poseableList == null) || source == null || source.rawAnimation == null || source.rawAnimation.transformAnimationCurves == null) return; 

            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return;

            foreach (var transform in animatable.animator.Bones.bones)
            {
                if (transform == null) continue;

                var bone = renderedBonesManager.FindPoseableBone(transform);
                if (bone == null) continue;

                string boneName = animatable.animator.RemapBoneName(transform.name).AsID();

                bool hasKeyframes = false;
                foreach(var info in source.rawAnimation.transformAnimationCurves)
                {
                    if (info.infoMain.curveIndex < 0) continue;

                    ITransformCurve curve = info.infoMain.isLinear ? source.rawAnimation.transformLinearCurves[info.infoMain.curveIndex] : source.rawAnimation.transformCurves[info.infoMain.curveIndex]; 
                    if (curve == null || curve.TransformName.AsID() != boneName || !curve.HasKeyframes) continue;

                    hasKeyframes = true;
                    break;
                }
                if (!hasKeyframes) continue;

                if (list != null) list.Add(bone.transform);
                if (poseableList != null) poseableList.Add(bone);
            }
        }

        private static readonly List<ProxyBone> tempProxyBones = new List<ProxyBone>();
        public static void AppendProxyBoneTargets(List<Transform> list)
        {
            if (list == null) return;

            tempProxyBones.Clear();
            foreach(var t in list)
            {
                if (t == null) continue;

                var proxyBone = t.GetComponent<ProxyBone>();
                if (proxyBone != null && !tempProxyBones.Contains(proxyBone)) tempProxyBones.Add(proxyBone);
            }

            foreach(var proxyBone in tempProxyBones)
            {
                if (proxyBone == null) continue;

                foreach(var binding in proxyBone.bindings)
                {
                    if (binding == null || binding.bone == null) continue;

                    if (!list.Contains(binding.bone)) list.Add(binding.bone); 
                }
            }
        }

        private void GetAllAnimatingBones(List<Transform> list)
        {
            GetAllPoseableBones(list, null);
            AppendProxyBoneTargets(list);
        }
        private void GetSelectedAnimatingBones(List<Transform> list)
        {
            GetSelectedPoseableBones(list, null);
            AppendProxyBoneTargets(list); 
        }

        #region Keyframes

        public void InsertKeyframes(AnimationSource source, List<Transform> targetTransforms, bool useReferencePose)
        {
            if (source == null || source.rawAnimation == null) return;

            bool isActiveSource = ReferenceEquals(source, CurrentSource);
            BeginNewAnimationEditRecord();
            RecordPose(source, targetTransforms, useReferencePose, useReferencePose && isActiveSource, isActiveSource, true, false, true);
            CommitAnimationEditRecord();
        }
        public void InsertKeyframesLocalSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            InsertKeyframes(CurrentSource, _tempTransforms2, true);
        }
        public void InsertKeyframesLocalAll()
        {
            _tempTransforms2.Clear();
            var source = CurrentSource;
            GetAllPoseableBonesWithKeyframes(source, _tempTransforms2, null);

            InsertKeyframes(source, _tempTransforms2, true);
        }
        public void InsertKeyframesGlobalSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            InsertKeyframes(CurrentSource, _tempTransforms2, false);  
        }
        public void InsertKeyframesGlobalAll()
        {
            _tempTransforms2.Clear(); 
            var source = CurrentSource;
            GetAllPoseableBonesWithKeyframes(source, _tempTransforms2, null); 

            InsertKeyframes(source, _tempTransforms2, false);
        }

        public void RebuildKeyframeAtTime(ImportedAnimatable animatable, AnimationSource source, float time, List<Transform> targetTransforms, bool onlyReAddChangedData = false, bool onlyTransformsWithKeyframesAtTime = true)
        {
            if (animatable == null || source == null || source.rawAnimation == null) return;

            bool HasTargetTransform(string name, out Transform transform)
            {
                transform = null;

                name = name.AsID();
                foreach(var t in targetTransforms) if (t.name.AsID() == name)
                    {
                        transform = t; 
                        return true;
                    }

                return false;
            }

            int frameIndex = timelineWindow.CalculateFrameAtTimelinePositionFloat(time);

            var returnPose = new AnimationUtils.Pose(animatable.animator);
            var animPose = animatable.RestPose.Duplicate().ApplyAnimation(source.rawAnimation, time, false, 1, null, WrapMode.Clamp, WrapMode.Clamp); // <- clamping is important here otherwise it could loop back and give an undesired pose
            
            animatable.RestPose.ApplyTo(animatable.animator);  
            animPose.ApplyTo(animatable.animator);

            var editRecord = BeginNewAnimationEditRecord();
            _tempCurves.Clear();
            _tempTransforms3.Clear();
            foreach (var info in source.rawAnimation.transformAnimationCurves)
            {
                if (info.infoMain.curveIndex < 0) continue;

                if (info.infoMain.isLinear)
                {
                    var curve = source.rawAnimation.transformLinearCurves[info.infoMain.curveIndex];
                    if (curve != null && HasTargetTransform(curve.TransformName, out var t))
                    {
                        if (onlyTransformsWithKeyframesAtTime)
                        {
                            bool hasKey = false;
                            if (curve.frames != null)
                            {
                                foreach(var frame in curve.frames) if (frame != null && frame.timelinePosition == frameIndex)
                                    {
                                        hasKey = true;
                                        break;
                                    }
                            }

                            if (!hasKey) continue;
                        }

                        editRecord.SetOriginalPoseTransformState(t);
                        editRecord.SetOriginalTransformLinearCurveState(curve, false);
                        _tempTransforms3.Add(t);
                        curve.DeleteFramesAt(frameIndex);
                    }
                } 
                else
                {
                    var curve = source.rawAnimation.transformCurves[info.infoMain.curveIndex]; 
                    if (curve != null && HasTargetTransform(curve.TransformName, out var t))
                    {
                        if (onlyTransformsWithKeyframesAtTime)
                        {
                            bool hasKey = false;
                            void CheckSubCurve(EditableAnimationCurve subCurve)
                            {
                                if (subCurve != null)
                                {
                                    if (subCurve.HasKeyAtFrame(frameIndex, timelineWindow.CalculateFrameAtTimelinePosition))
                                    {
                                        hasKey = true;
                                    }
                                    else
                                    {
                                        _tempCurves.Add(subCurve); // sub curve does not have a key at target time, so add it to a list where the newly added key will be removed. Necessary because transform curves are evaluated as a whole
                                    }
                                }
                            }

                            CheckSubCurve(curve.localPositionCurveX);
                            CheckSubCurve(curve.localPositionCurveY);
                            CheckSubCurve(curve.localPositionCurveZ);

                            CheckSubCurve(curve.localRotationCurveX);
                            CheckSubCurve(curve.localRotationCurveY);
                            CheckSubCurve(curve.localRotationCurveZ);
                            CheckSubCurve(curve.localRotationCurveW);

                            CheckSubCurve(curve.localScaleCurveX);
                            CheckSubCurve(curve.localScaleCurveY);
                            CheckSubCurve(curve.localScaleCurveZ);  

                            if (!hasKey) continue;                          
                        }

                        editRecord.SetOriginalPoseTransformState(t);
                        editRecord.SetOriginalTransformCurveState(curve, false);
                        _tempTransforms3.Add(t);
                        _tempTransformCurves.Clear();
                        _tempTransformCurves.Add(curve);
                        IterateTransformCurves(_tempTransformCurves, (EditableAnimationCurve curve, TimelinePositionToFrameIndex getFrameIndex, List<AnimationCurveEditor.KeyframeStateRaw> keyframesEdited) =>
                        {

                            keyframesEdited.RemoveAll(i => getFrameIndex((decimal)i.time) == frameIndex);  

                        }, timelineWindow.CalculateFrameAtTimelinePosition, editRecord);  
                        _tempTransformCurves.Clear(); 
                    }
                }
            }
            RecordPose(source, _tempTransforms3, false, false, false, true, onlyReAddChangedData, false);   

            animatable.RestPose.ApplyTo(animatable.animator);
            returnPose.ApplyTo(animatable.animator);

            foreach(var curve in _tempCurves)
            {
                if (curve == null) continue;
                curve.DeleteKeysAt(time, timelineWindow.CalculateFrameAtTimelinePosition); // sub curves in this list did not have a key at this time, so remove any that were added
            }

            foreach(var transform in _tempTransforms3)
            {
                if (source.rawAnimation.TryGetTransformCurves(transform.name, out _, out _, out var mainCurve, out var baseCurve))
                {
                    if (mainCurve is TransformCurve tc) editRecord.RecordTransformCurveEdit(tc, false);
                    if (mainCurve is TransformLinearCurve tlc) editRecord.RecordTransformLinearCurveEdit(tlc, false);
                    
                    if (baseCurve is TransformCurve btc) editRecord.RecordTransformCurveEdit(btc, true);
                    if (baseCurve is TransformLinearCurve btlc) editRecord.RecordTransformLinearCurveEdit(btlc, true); 
                }
            }

            _tempTransforms3.Clear();
            _tempCurves.Clear();

            CommitAnimationEditRecord();
        }
        public void ReevaluateKeyframeAtTime(ImportedAnimatable animatable, AnimationSource source, float time, List<Transform> targetTransforms) => RebuildKeyframeAtTime(animatable, source, time, targetTransforms, true);

        public void RebuildKeyframeSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            RebuildKeyframeAtTime(ActiveAnimatable, CurrentSource, PlaybackPosition, _tempTransforms2, false);
        }
        public void RebuildKeyframeAll()
        {
            _tempTransforms2.Clear();
            GetAllPoseableBones(_tempTransforms2, null);

            RebuildKeyframeAtTime(ActiveAnimatable, CurrentSource, PlaybackPosition, _tempTransforms2, false); 
        }

        public void ReevaluateKeyframeSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            ReevaluateKeyframeAtTime(ActiveAnimatable, CurrentSource, PlaybackPosition, _tempTransforms2);
        }
        public void ReevaluateKeyframeAll()
        {
            _tempTransforms2.Clear();
            GetAllPoseableBones(_tempTransforms2, null);

            ReevaluateKeyframeAtTime(ActiveAnimatable, CurrentSource, PlaybackPosition, _tempTransforms2);
        }

        public void SnapKeyframesToFrameTimes()
        {
            if (keyframeInstances != null)
            {
                float frameStep = CurrentFrameStep;
                foreach (var entry in keyframeInstances)
                {
                    var key = entry.Value;
                    if (key == null) continue;

                    if (key.curves != null)
                    {
                        foreach(var curve in key.curves)
                        {
                            if (curve == null) continue;
                            
                            for(int a = 0; a < curve.length; a++)
                            {
                                var kf = curve[a];
                                int frameTime = timelineWindow.CalculateFrameAtTimelinePosition((decimal)kf.time);
                                float snappedTime = frameTime * frameStep;
                                if (frameTime == entry.Key && !curve.HasKeyAtTime((decimal)snappedTime)) 
                                {
                                    kf.time = snappedTime; 
                                    curve[a] = kf;
                                } 
                            }
                        }
                    }
                }

                RefreshKeyframes();
                CurrentSource.MarkAsDirty();
            }
        }

        #endregion

        #region Flip Pose
        /// <summary>
        /// Will append mirrored transform equivalents to the given list
        /// </summary>
        public static void FlipPose(UndoableEditAnimationSourceData editRecord, Transform root, List<Transform> transforms, bool includeLeft = true, bool includeRight = true, bool ignoreUnmirrorableBones = false, bool useWorldSpace = false, bool appendMirrorTransforms = true, bool mirrorRootPosition = true, AnimationUtils.Pose restPoseOverride = null, bool useLocalSpace = false)
        {
            _tempTransforms.Clear();
            _tempTransformStates.Clear();

            // The mirror plane is defined by the static frame the root bone lives in (the root bone's parent), never by the root bone's own
            // (possibly rotated) axes. All states are snapshotted and mirrored in world space, then applied parent-first in world space, so
            // no bone depends on a stale or virtual parent transform.
            Transform frame = root == null ? null : root.parent;
            Matrix4x4 frameL2W = frame == null ? Matrix4x4.identity : frame.localToWorldMatrix;
            Matrix4x4 frameW2L = frame == null ? Matrix4x4.identity : frame.worldToLocalMatrix;
            Quaternion frameRot = frame == null ? Quaternion.identity : frame.rotation;
            Quaternion iFrameRot = Quaternion.Inverse(frameRot);

            var restAnimator = root == null ? null : root.GetComponentInParent<CustomAnimator>();

            // The mirror plane passes through the frame's origin (scene center) when the root position is mirrored, otherwise through the root's own position so it stays put.
            float centerX = 0f;
            if (!mirrorRootPosition && root != null) centerX = frameW2L.MultiplyPoint(root.position).x;

            Quaternion GetRestLocalRotation(Transform t)
            {
                if (restPoseOverride != null && restPoseOverride.TryGetValue(AnimationUtils.TransformLocalRotationWKey(t.name), out _)) 
                {
                    var frameData = AnimationUtils.GetPoseTransformFrame(t.name, restPoseOverride);
                    if (frameData != null) return frameData.data.localRotation;
                }
                if (restAnimator != null && restAnimator.TryGetPreInitializedBindState(t, out var bind)) return bind.localRotation;
                return t.localRotation;
            }

            // World-space rotation of a bone in its rest pose, composed up to the static frame.
            Quaternion GetRestWorldRotation(Transform t)
            {
                Quaternion rot = Quaternion.identity;
                var current = t;
                while (current != null && current != frame)
                {
                    rot = GetRestLocalRotation(current) * rot;
                    current = current.parent;
                }
                return frameRot * rot;
            }

            // Mirrors the world rotation delta from rest of the source bone, then applies it to the target bone's rest rotation.
            Quaternion MirrorRotation(Quaternion sourceRot, Quaternion sourceRest, Quaternion targetRest)
            {
                Quaternion delta = sourceRot * Quaternion.Inverse(sourceRest);
                Quaternion deltaFrame = iFrameRot * delta * frameRot;
                Maths.MirrorPositionAndRotationX(Vector3.zero, deltaFrame, out _, out var mirroredFrame);
                return (frameRot * mirroredFrame * iFrameRot) * targetRest;
            }

            void MirrorWorld(ref TransformState state, Quaternion sourceRest, Quaternion targetRest)
            {
                var p = frameW2L.MultiplyPoint(state.pos);
                p.x = 2f * centerX - p.x;
                state.pos = frameL2W.MultiplyPoint(p);
                state.rot = MirrorRotation(state.rot, sourceRest, targetRest);
            }

            Quaternion MirrorDeltaWorld(Quaternion deltaWorld)
            {
                Quaternion deltaFrame = iFrameRot * deltaWorld * frameRot;
                Maths.MirrorPositionAndRotationX(Vector3.zero, deltaFrame, out _, out var mirroredFrame);
                return frameRot * mirroredFrame * iFrameRot;
            }

            Vector3 MirrorDirectionFrame(Vector3 direction)
            {
                Vector3 d = iFrameRot * direction;
                d.x = -d.x;
                return frameRot * d;
            }

            // Local space variant: mirrors the source bone's transform relative to its own parent and expresses it relative to the target's parent,
            // so the result stays attached to the target's parent regardless of whether that parent was mirrored/moved.
            bool TryMirrorLocal(Transform source, TransformState sourceState, Transform target, out Vector3 localPos, out Quaternion localRot)
            {
                localPos = default;
                localRot = Quaternion.identity;

                var sourceParent = source.parent;
                var targetParent = target.parent;
                if (sourceParent == null || targetParent == null) return false;

                sourceParent.GetPositionAndRotation(out var parentPos, out var parentRot);
                Quaternion iParentRot = Quaternion.Inverse(parentRot);

                Quaternion restSourceParent = GetRestWorldRotation(sourceParent);
                Quaternion restTargetParent = GetRestWorldRotation(targetParent);
                Quaternion iRestTargetParent = Quaternion.Inverse(restTargetParent);
                Quaternion restSource = GetRestWorldRotation(source);
                Quaternion restTarget = GetRestWorldRotation(target);

                // Position: parent-local offset -> rest-aligned world axes -> mirror -> target parent's local axes
                Vector3 offsetRestAligned = restSourceParent * (iParentRot * (sourceState.pos - parentPos));
                localPos = iRestTargetParent * MirrorDirectionFrame(offsetRestAligned);

                // Rotation: mirror the parent-local rotation delta from rest, then apply it to the target's parent-local rest rotation
                Quaternion rel = iParentRot * sourceState.rot;
                Quaternion relRest = Quaternion.Inverse(restSourceParent) * restSource;
                Quaternion relDelta = rel * Quaternion.Inverse(relRest);
                Quaternion worldDelta = restSourceParent * relDelta * Quaternion.Inverse(restSourceParent);
                Quaternion targetRelDelta = iRestTargetParent * MirrorDeltaWorld(worldDelta) * restTargetParent;
                localRot = targetRelDelta * (iRestTargetParent * restTarget);
                return true;
            }

            void AddTransformState(Transform transform)
            {
                var state = new TransformState();
                transform.GetPositionAndRotation(out state.pos, out state.rot);
                state.localScale = transform.localScale;
                _tempTransformStates[transform] = state;
            }

            Transform FindMirror(Transform transform)
            {
                if (root == null) return null;
                string mirroredName = Utils.GetMirroredName(transform.name, includeLeft, includeRight);
                return mirroredName != transform.name ? root.FindDeepChild(mirroredName) : null;
            }

            foreach (var transform in transforms)
            {
                if (transform == null || _tempTransformStates.ContainsKey(transform)) continue;

                AddTransformState(transform);
                var mirrorTransform = FindMirror(transform);
                if (mirrorTransform != null)
                {
                    if (!_tempTransformStates.ContainsKey(mirrorTransform)) AddTransformState(mirrorTransform);
                    if (appendMirrorTransforms && !transforms.Contains(mirrorTransform)) _tempTransforms.Add(mirrorTransform);
                }
            }
            if (appendMirrorTransforms) foreach (var append in _tempTransforms) if (!transforms.Contains(append)) transforms.Add(append);

            int Depth(Transform t)
            {
                int d = 0;
                while (t != null) { d++; t = t.parent; }
                return d;
            }

            var ordered = new List<(Transform transform, TransformState state, bool isLocal, Vector3 localPos, Quaternion localRot)>();
            foreach (var transform in transforms)
            {
                if (transform == null) continue;

                var state = _tempTransformStates[transform];
                var sourceTransform = transform;
                var mirrorTransform = FindMirror(transform);
                if (mirrorTransform != null && _tempTransformStates.TryGetValue(mirrorTransform, out var mirrorState)) { state = mirrorState; sourceTransform = mirrorTransform; }
                else if (ignoreUnmirrorableBones) continue;

                if (useLocalSpace && TryMirrorLocal(sourceTransform, state, transform, out var mirroredLocalPos, out var mirroredLocalRot))
                {
                    ordered.Add((transform, state, true, mirroredLocalPos, mirroredLocalRot));
                    continue;
                }

                MirrorWorld(ref state, GetRestWorldRotation(sourceTransform), GetRestWorldRotation(transform));
                ordered.Add((transform, state, false, default, default));
            }
            ordered.Sort((a, b) => Depth(a.transform).CompareTo(Depth(b.transform)));

            foreach (var (transform, state, isLocal, localPos, localRot) in ordered)
            {
                editRecord?.SetOriginalPoseTransformState(transform);

                if (isLocal)
                {
                    // Parents are applied first, so the parent's transform is already final here
                    transform.parent.GetPositionAndRotation(out var parentPos, out var parentRot);
                    transform.SetPositionAndRotation(parentPos + parentRot * localPos, parentRot * localRot);
                }
                else
                {
                    transform.SetPositionAndRotation(state.pos, state.rot);
                }
                transform.localScale = state.localScale;

                editRecord?.RecordPoseTransformState(transform);
            }

            _tempTransforms.Clear(); 
            _tempTransformStates.Clear();
        }
        public void FlipPose() => FlipPose(true, true);
        public void FlipPose(bool includeLeft, bool includeRight, bool ignoreUnmirrorableBones = false, bool useWorldSpace = false, bool mirrorRootPosition = true)
        {
            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return;

            _tempTransforms2.Clear();
            GetAllAnimatingBones(_tempTransforms2);
            
            var editRecord = BeginNewAnimationEditRecord();

            Transform root = animatable.instance.transform;
            if (animatable.animator != null) root = animatable.animator.RootBoneUnity;
            FlipPose(editRecord, root, _tempTransforms2, includeLeft, includeRight, ignoreUnmirrorableBones, false, true, mirrorRootPosition, animatable.RestPose);

            if (CanRecord) RecordPose(_tempTransforms2, true, true);
            CommitAnimationEditRecord();
        }
        public void FlipPoseSelected() => FlipPoseSelected(true, true);
        public void FlipPoseKeepRootPosition() => FlipPose(true, true, false, false, false);
        public void FlipPoseSelectedKeepRootPosition() => FlipPoseSelected(true, true, false, false, false);
        public void MirrorPoseLRKeepRootPosition() => FlipPose(false, true, true, false, false);
        public void MirrorPoseLRSelectedKeepRootPosition() => FlipPoseSelected(false, true, true, false, false);
        public void MirrorPoseRLKeepRootPosition() => FlipPose(true, false, true, false, false);
        public void MirrorPoseRLSelectedKeepRootPosition() => FlipPoseSelected(true, false, true, false, false);
        public void FlipPoseSelected(bool includeLeft, bool includeRight, bool ignoreUnmirrorableBones = false, bool useWorldSpace = false, bool mirrorRootPosition = true)
        {
            if (runtimeEditor == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return;

            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            Transform root = animatable.instance.transform;
            if (animatable.animator != null) root = animatable.animator.RootBoneUnity;

            FlipPose(editRecord, root, _tempTransforms2, includeLeft, includeRight, ignoreUnmirrorableBones, false, true, mirrorRootPosition, animatable.RestPose, true); // Partial selections are mirrored in local space so bones stay attached to their parents

            if (CanRecord) RecordPose(_tempTransforms2, true, true);
            CommitAnimationEditRecord();
        }
        #endregion

        #region Flip Animation

        protected struct FlipAnimationSample
        {
            public Vector3 pos;
            public Quaternion rot;
            public Vector3 scale;
        }

        protected static EditableAnimationCurve GetTransformCurveChannel(TransformCurve curve, int channel)
        {
            if (curve == null) return null;
            switch (channel)
            {
                case 0: return curve.localPositionCurveX;
                case 1: return curve.localPositionCurveY;
                case 2: return curve.localPositionCurveZ;
                case 3: return curve.localRotationCurveX;
                case 4: return curve.localRotationCurveY;
                case 5: return curve.localRotationCurveZ;
                case 6: return curve.localRotationCurveW;
                case 7: return curve.localScaleCurveX;
                case 8: return curve.localScaleCurveY;
                default: return curve.localScaleCurveZ;
            }
        }
        protected static void SetTransformCurveChannel(TransformCurve curve, int channel, EditableAnimationCurve value)
        {
            switch (channel)
            {
                case 0: curve.localPositionCurveX = value; break;
                case 1: curve.localPositionCurveY = value; break;
                case 2: curve.localPositionCurveZ = value; break;
                case 3: curve.localRotationCurveX = value; break;
                case 4: curve.localRotationCurveY = value; break;
                case 5: curve.localRotationCurveZ = value; break;
                case 6: curve.localRotationCurveW = value; break;
                case 7: curve.localScaleCurveX = value; break;
                case 8: curve.localScaleCurveY = value; break;
                default: curve.localScaleCurveZ = value; break;
            }
        }
        protected static float GetFlipAnimationSampleComponent(FlipAnimationSample sample, int channel)
        {
            switch (channel)
            {
                case 0: return sample.pos.x;
                case 1: return sample.pos.y;
                case 2: return sample.pos.z;
                case 3: return sample.rot.x;
                case 4: return sample.rot.y;
                case 5: return sample.rot.z;
                case 6: return sample.rot.w;
                case 7: return sample.scale.x;
                case 8: return sample.scale.y;
                default: return sample.scale.z;
            }
        }
        protected static Quaternion AlignQuaternion(Quaternion q, Quaternion reference) => Quaternion.Dot(q, reference) < 0f ? new Quaternion(-q.x, -q.y, -q.z, -q.w) : q;

        public void FlipAnimation() => FlipAnimation(true, true, false, true);
        public void FlipAnimationKeepRootPosition() => FlipAnimation(true, true, false, false);
        public void FlipAnimationLR() => FlipAnimation(false, true, true, true);
        public void FlipAnimationLRKeepRootPosition() => FlipAnimation(false, true, true, false);
        public void FlipAnimationRL() => FlipAnimation(true, false, true, true);
        public void FlipAnimationRLKeepRootPosition() => FlipAnimation(true, false, true, false);

        public void FlipAnimationProperties() => FlipAnimation(true, true, false, true, true);
        public void FlipAnimationPropertiesKeepRootPosition() => FlipAnimation(true, true, false, false, true);

        public void ExportFlipAnimation() => ExportFlippedAnimation(false, true);
        public void ExportFlipAnimationKeepRootPosition() => ExportFlippedAnimation(false, false);
        public void ExportFlipAnimationProperties() => ExportFlippedAnimation(true, true);
        public void ExportFlipAnimationPropertiesKeepRootPosition() => ExportFlippedAnimation(true, false);

        /// <summary>
        /// Flips the entire animation at the keyframe level. Every key keeps its time and tangent settings; only values (and tangent slopes) are replaced.
        /// Values are produced by sampling the full pose at each key time and running it through <see cref="FlipPose(UndoableEditAnimationSourceData, Transform, List{Transform}, bool, bool, bool, bool, bool, bool, AnimationUtils.Pose)"/>,
        /// so the result matches mirroring key pose by key pose. Mirrored bone pairs swap key layouts, since a bone receives the motion of its mirror counterpart.
        /// </summary>
        public void FlipAnimation(bool includeLeft, bool includeRight, bool ignoreUnmirrorableBones, bool mirrorRootPosition) => FlipAnimation(includeLeft, includeRight, ignoreUnmirrorableBones, mirrorRootPosition, false);
        public bool FlipAnimation(bool includeLeft, bool includeRight, bool ignoreUnmirrorableBones, bool mirrorRootPosition, bool flipProperties)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return false;

            var animatable = ActiveAnimatable;
            if (animatable == null || animatable.animator == null) return false;

            var animation = source.rawAnimation;
            if (animation.transformAnimationCurves == null) return false;

            var animator = animatable.animator;
            Transform root = animator.RootBoneUnity;
            if (root == null) root = animatable.instance.transform;

            var curveStructureBefore = UndoableEditAnimationSourceData.CurveStructure.Capture(animation);

            var restPose = animatable.RestPose;
            int fps = animation.framesPerSecond;
            const float epsilon = 0.001f;

            var bones = new List<Transform>();
            GetAllAnimatingBones(bones);

            var originalStates = new Dictionary<Transform, FlipAnimationSample>();
            foreach (var bone in bones) if (bone != null && !originalStates.ContainsKey(bone)) originalStates[bone] = new FlipAnimationSample() { pos = bone.localPosition, rot = bone.localRotation, scale = bone.localScale };

            var curveTransforms = new List<(ITransformCurve curve, Transform transform)>();
            var curvesByTransform = new Dictionary<Transform, ITransformCurve>();
            foreach (var info in animation.transformAnimationCurves)
            {
                if (info.infoMain.curveIndex < 0) continue;

                ITransformCurve curve = info.infoMain.isLinear ? (ITransformCurve)animation.transformLinearCurves[info.infoMain.curveIndex] : animation.transformCurves[info.infoMain.curveIndex];
                if (curve == null) continue;

                var transform = animator.FindTransformInHierarchy(curve.TransformName);
                if (transform == null || curvesByTransform.ContainsKey(transform)) continue;

                curveTransforms.Add((curve, transform));
                curvesByTransform[transform] = curve;
                if (!originalStates.ContainsKey(transform))
                {
                    bones.Add(transform);
                    originalStates[transform] = new FlipAnimationSample() { pos = transform.localPosition, rot = transform.localRotation, scale = transform.localScale };
                }
            }

            // Bones that receive mirrored motion but have no curve of their own get a new curve (created empty, then filled using the counterpart's key layout).
            var curveSnapshot = new List<(ITransformCurve curve, Transform transform)>(curveTransforms);
            foreach (var (curve, transform) in curveSnapshot)
            {
                if (!(curve is TransformCurve)) continue;

                string targetName = Utils.GetMirroredName(transform.name);
                if (targetName == transform.name) continue;

                var target = root.FindDeepChild(targetName);
                if (target == null || curvesByTransform.ContainsKey(target)) continue;
                if (Utils.GetMirroredName(target.name, includeLeft, includeRight) == target.name) continue; // Target is outside of the mirrored side(s)

                string curveName = animator.avatar == null ? target.name : animator.avatar.Remap(target.name);
                AnimationUtils.InsertIntoTransformCurve(curveName, animation, (ITransformCurve newCurve) => { }, restPose);
                if (!animation.TryGetTransformCurve(curveName, out var createdCurve)) continue;

                curveTransforms.Add((createdCurve, target));
                curvesByTransform[target] = createdCurve;
                if (!originalStates.ContainsKey(target))
                {
                    bones.Add(target);
                    originalStates[target] = new FlipAnimationSample() { pos = target.localPosition, rot = target.localRotation, scale = target.localScale };
                }
            }

            var sampleCache = new Dictionary<float, Dictionary<Transform, FlipAnimationSample>>();
            Dictionary<Transform, FlipAnimationSample> Sample(float time)
            {
                if (sampleCache.TryGetValue(time, out var result)) return result;

                foreach (var pair in originalStates) pair.Key.SetLocalPositionAndRotation(pair.Value.pos, pair.Value.rot);
                if (restPose != null) restPose.ApplyTo(animator);

                foreach (var (curve, transform) in curveTransforms)
                {
                    if (curve is TransformCurve tc)
                    {
                        Vector3 p = transform.localPosition;
                        if (TransformCurve.Validate(tc.localPositionCurveX)) p.x = tc.localPositionCurveX.Evaluate(time);
                        if (TransformCurve.Validate(tc.localPositionCurveY)) p.y = tc.localPositionCurveY.Evaluate(time);
                        if (TransformCurve.Validate(tc.localPositionCurveZ)) p.z = tc.localPositionCurveZ.Evaluate(time);

                        Quaternion r = transform.localRotation;
                        bool rotationAnimated = false;
                        if (TransformCurve.Validate(tc.localRotationCurveX)) { r.x = tc.localRotationCurveX.Evaluate(time); rotationAnimated = true; }
                        if (TransformCurve.Validate(tc.localRotationCurveY)) { r.y = tc.localRotationCurveY.Evaluate(time); rotationAnimated = true; }
                        if (TransformCurve.Validate(tc.localRotationCurveZ)) { r.z = tc.localRotationCurveZ.Evaluate(time); rotationAnimated = true; }
                        if (TransformCurve.Validate(tc.localRotationCurveW)) { r.w = tc.localRotationCurveW.Evaluate(time); rotationAnimated = true; }
                        if (rotationAnimated) r = Quaternion.Normalize(r);

                        Vector3 s = transform.localScale;
                        if (TransformCurve.Validate(tc.localScaleCurveX)) s.x = tc.localScaleCurveX.Evaluate(time);
                        if (TransformCurve.Validate(tc.localScaleCurveY)) s.y = tc.localScaleCurveY.Evaluate(time);
                        if (TransformCurve.Validate(tc.localScaleCurveZ)) s.z = tc.localScaleCurveZ.Evaluate(time);

                        transform.SetLocalPositionAndRotation(p, r);
                        transform.localScale = s;
                    }
                    else if (curve is TransformLinearCurve tlc)
                    {
                        if (tlc.frames == null || tlc.frames.Length == 0) continue;

                        float length = tlc.GetLengthInSeconds(fps);
                        var data = tlc.Evaluate(length <= 0f ? 0f : Mathf.Clamp01(time / length));
                        transform.SetLocalPositionAndRotation(data.localPosition, Quaternion.Normalize(data.localRotation));
                        transform.localScale = data.localScale;
                    }
                }

                FlipPose(null, root, bones, includeLeft, includeRight, ignoreUnmirrorableBones, false, false, mirrorRootPosition, restPose);

                result = new Dictionary<Transform, FlipAnimationSample>();
                foreach (var bone in bones) if (bone != null) result[bone] = new FlipAnimationSample() { pos = bone.localPosition, rot = bone.localRotation, scale = bone.localScale };
                sampleCache[time] = result;
                return result;
            }

            var pendingEdits = new List<Action>();
            var editedCurves = new List<ITransformCurve>();
            var missingCurveWarnings = new List<string>();

            try
            {
                foreach (var (curve, transform) in curveTransforms)
                {
                    // The bone receives the motion of its mirror counterpart, so it also takes on the counterpart's key layout.
                    ITransformCurve layout = curve;
                    string mirroredName = Utils.GetMirroredName(transform.name, includeLeft, includeRight);
                    if (mirroredName != transform.name)
                    {
                        var mirrorTransform = root.FindDeepChild(mirroredName);
                        if (mirrorTransform != null)
                        {
                            if (curvesByTransform.TryGetValue(mirrorTransform, out var mirrorCurve) && mirrorCurve.GetType() == curve.GetType()) layout = mirrorCurve;
                        }
                    }

                    string counterpartName = Utils.GetMirroredName(transform.name);
                    if (counterpartName != transform.name)
                    {
                        var counterpart = root.FindDeepChild(counterpartName);
                        if (counterpart != null && !curvesByTransform.ContainsKey(counterpart)) missingCurveWarnings.Add(counterpartName);
                    }

                    if (curve is TransformCurve tc && layout is TransformCurve layoutTc)
                    {
                        var rotationTimes = new SortedSet<float>();
                        for (int ch = 3; ch <= 6; ch++)
                        {
                            var channel = GetTransformCurveChannel(layoutTc, ch);
                            if (!TransformCurve.Validate(channel)) continue;
                            foreach (var key in channel.Keys) rotationTimes.Add(key.time);
                        }

                        var alignedRotations = new Dictionary<float, Quaternion>();
                        bool hasPrev = false;
                        Quaternion prev = Quaternion.identity;
                        foreach (var t in rotationTimes)
                        {
                            var q = Sample(t)[transform].rot;
                            if (hasPrev) q = AlignQuaternion(q, prev);
                            alignedRotations[t] = q;
                            prev = q;
                            hasPrev = true;
                        }

                        var newKeys = new AnimationCurveEditor.KeyframeStateRaw[10][];
                        var layoutChannels = new EditableAnimationCurve[10];
                        for (int ch = 0; ch < 10; ch++)
                        {
                            var layoutChannel = GetTransformCurveChannel(layoutTc, ch);
                            if (!TransformCurve.Validate(layoutChannel)) continue;

                            bool isRotation = ch >= 3 && ch <= 6;
                            layoutChannels[ch] = layoutChannel;
                            var keys = (AnimationCurveEditor.KeyframeStateRaw[])layoutChannel.Keys.Clone();
                            for (int k = 0; k < keys.Length; k++)
                            {
                                var key = keys[k];
                                float t = key.time;

                                var sample = Sample(t)[transform];
                                if (isRotation) sample.rot = alignedRotations[t];
                                float value = GetFlipAnimationSampleComponent(sample, ch);

                                float ValueAt(float time)
                                {
                                    var s = Sample(time)[transform];
                                    if (isRotation) s.rot = AlignQuaternion(s.rot, sample.rot);
                                    return GetFlipAnimationSampleComponent(s, ch);
                                }

                                if (!float.IsInfinity(key.inTangent)) key.inTangent = (value - ValueAt(t - epsilon)) / epsilon;
                                if (!float.IsInfinity(key.outTangent)) key.outTangent = (ValueAt(t + epsilon) - value) / epsilon;
                                key.value = value;

                                keys[k] = key;
                            }
                            newKeys[ch] = keys;
                        }

                        editedCurves.Add(tc);
                        pendingEdits.Add(() =>
                        {
                            for (int ch = 0; ch < 10; ch++)
                            {
                                var existing = GetTransformCurveChannel(tc, ch);
                                if (newKeys[ch] != null)
                                {
                                    if (existing != null)
                                    {
                                        existing.Keys = newKeys[ch];
                                    }
                                    else
                                    {
                                        var created = layoutChannels[ch].Duplicate();
                                        created.Keys = newKeys[ch];
                                        SetTransformCurveChannel(tc, ch, created);
                                    }
                                }
                                else if (existing != null)
                                {
                                    existing.Keys = new AnimationCurveEditor.KeyframeStateRaw[0];
                                }
                            }
                            tc.RefreshCachedLength(fps);
                        });
                    }
                    else if (curve is TransformLinearCurve tlc && layout is TransformLinearCurve layoutTlc)
                    {
                        if (layoutTlc.frames == null) continue;

                        var frames = new ITransformCurve.Frame[layoutTlc.frames.Length];
                        bool hasPrev = false;
                        Quaternion prev = Quaternion.identity;
                        for (int i = 0; i < frames.Length; i++)
                        {
                            var frame = layoutTlc.frames[i].Duplicate();
                            var sample = Sample(frame.GetTime(fps))[transform];
                            if (hasPrev) sample.rot = AlignQuaternion(sample.rot, prev);
                            prev = sample.rot;
                            hasPrev = true;

                            frame.data = new ITransformCurve.Data() { localPosition = sample.pos, localRotation = sample.rot, localScale = sample.scale };
                            frames[i] = frame;
                        }

                        editedCurves.Add(tlc);
                        pendingEdits.Add(() =>
                        {
                            tlc.frames = frames;
                            tlc.RefreshCachedLength(fps);
                        });
                    }
                }
            }
            finally
            {
                foreach (var pair in originalStates)
                {
                    pair.Key.SetLocalPositionAndRotation(pair.Value.pos, pair.Value.rot); 
                    pair.Key.localScale = pair.Value.scale;
                }
            }

            if (missingCurveWarnings.Count > 0) swole.LogWarning($"[{nameof(FlipAnimation)}] Could not create curves for the following bones (only non-linear transform curves can be mirrored onto bones without curves), so motion mirrored onto them was skipped: {string.Join(", ", missingCurveWarnings)}");

            if (flipProperties && includeLeft && includeRight)
            {
                var propertyFlip = BuildPropertyFlip(animation);
                if (propertyFlip != null) pendingEdits.Add(propertyFlip);
            }

            if (pendingEdits.Count <= 0) return false;

            var editRecord = BeginNewAnimationEditRecord();
            editRecord.SetOriginalCurveStructure(curveStructureBefore);

            foreach (var curve in editedCurves)
            {
                if (curve is TransformCurve tc) editRecord.SetOriginalRawTransformCurveState(tc);
                else if (curve is TransformLinearCurve tlc) editRecord.SetOriginalRawTransformLinearCurveState(tlc);
            }

            foreach (var edit in pendingEdits) edit.Invoke();

            editRecord.RecordCurveStructure();

            foreach (var curve in editedCurves)
            {
                if (curve is TransformCurve tc) editRecord.RecordRawTransformCurveEdit(tc);
                else if (curve is TransformLinearCurve tlc) editRecord.RecordRawTransformLinearCurveEdit(tlc);
            }

            source.MarkAsDirty();
            RedrawAllCurves();
            RefreshTimeline();

            animatable.setNextPoseAsReference = true; 
            RefreshFlaggedReferencePoses();

            CommitAnimationEditRecord();
            return true;
        }

        #region Property Flipping

        protected static IPropertyCurve GetPropertyCurveObj(CustomAnimation animation, CustomAnimation.CurveInfo info)
        {
            if (info.curveIndex < 0) return null;
            if (info.isLinear) return animation.propertyLinearCurves != null && info.curveIndex < animation.propertyLinearCurves.Length ? animation.propertyLinearCurves[info.curveIndex] : null;
            return animation.propertyCurves != null && info.curveIndex < animation.propertyCurves.Length ? animation.propertyCurves[info.curveIndex] : null;
        }

        protected static void SetPropertyCurveName(IPropertyCurve curve, string name)
        {
            if (curve is PropertyCurve pc) pc.name = name;
            else if (curve is PropertyLinearCurve plc) plc.name = name;
        }

        /// <summary>
        /// Returns an action that trades the curves of mirrored properties by swapping their names. A property whose counterpart has no curve is moved onto the counterpart's name.
        /// </summary>
        protected Action BuildPropertyFlip(CustomAnimation animation)
        {
            if (animation.propertyAnimationCurves == null || animation.propertyAnimationCurves.Length == 0) return null;

            var pairs = animation.propertyAnimationCurves;
            var names = new List<string>();
            var indexByName = new Dictionary<string, int>();
            for (int a = 0; a < pairs.Length; a++)
            {
                var curve = GetPropertyCurveObj(animation, pairs[a].infoMain) ?? GetPropertyCurveObj(animation, pairs[a].infoBase);
                string n = curve?.PropertyString;
                if (string.IsNullOrEmpty(n) || indexByName.ContainsKey(n)) continue;
                indexByName[n] = a;
                names.Add(n);
            }

            var counterparts = Utils.BuildMirroredNameMap(names);

            if (counterparts.Count == 0) return null;

            return () =>
            {
                var newNames = new Dictionary<IPropertyCurve, string>();
                foreach (var pair in counterparts)
                {
                    if (!indexByName.TryGetValue(pair.Key, out int idx)) continue;
                    var info = pairs[idx];
                    var main = GetPropertyCurveObj(animation, info.infoMain);
                    var baseCurve = GetPropertyCurveObj(animation, info.infoBase);
                    if (main != null) newNames[main] = pair.Value;
                    if (baseCurve != null) newNames[baseCurve] = pair.Value;
                }
                foreach (var pair in newNames) SetPropertyCurveName(pair.Key, pair.Value);
            };
        }

        /// <summary>
        /// Exports a flipped version of the selected animation to its linked package under the mirrored name. Requires a package link.
        /// </summary>
        public void ExportFlippedAnimation(bool flipProperties, bool mirrorRootPosition)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            if (!ContentManager.TryFindLocalPackage(source.package, out ContentManager.LocalPackage pkg))
            {
                swole.LogWarning($"[{nameof(ExportFlippedAnimation)}] The selected animation has no valid package link.");
                return;
            }

            string flippedName = Utils.GetMirroredName(source.DisplayName);
            if (flippedName == source.DisplayName)
            {
                swole.LogWarning($"[{nameof(ExportFlippedAnimation)}] Could not determine a mirrored name for '{source.DisplayName}'.");
                return;
            }

            if (!FlipAnimation(true, true, false, mirrorRootPosition, flipProperties))
            {
                swole.LogWarning($"[{nameof(ExportFlippedAnimation)}] Flipping produced no changes; nothing was exported.");
                return;
            }

            try
            {
                var compiled = source.CompiledAnimation.Duplicate(); // Deep copy; compiled data shares curve objects with the source, which Undo() reverts in place
                var info = compiled.ContentInfo;
                info.name = flippedName;
                var flipped = (CustomAnimation)compiled.CreateCopyAndReplaceContentInfo(info);

                SwolePackage editPkg = SwolePackage.Create(pkg);
                string oldFilePath = null;
                if (pkg.Content.TryFind<CustomAnimation>(out var toReplace, flippedName))
                {
                    if (pkg.workingDirectory != null) oldFilePath = System.IO.Path.Combine(pkg.workingDirectory.FullName, $"{toReplace.SerializedName}.{ContentManager.swoleFileExtension_Animation}");
                    editPkg.Replace(toReplace, flipped);
                }
                else editPkg.Add(flipped); 
                pkg.Content = editPkg;
                if (pkg.workingDirectory != null)
                {
                    string newFilePath = System.IO.Path.Combine(pkg.workingDirectory.FullName, $"{flipped.SerializedName}.{ContentManager.swoleFileExtension_Animation}");
                    var stale = (oldFilePath != null && !string.Equals(oldFilePath, newFilePath, StringComparison.OrdinalIgnoreCase)) ? new string[] { oldFilePath } : null; // A previous export may have been saved under a different file name
                    ContentManager.SavePackageContent(pkg.workingDirectory.FullName, pkg.Content, new IContent[] { flipped }, stale, null); // Only writes the flipped animation instead of the whole package
                }
                else ContentManager.SavePackage(pkg, null); 
            }
            catch (Exception ex)
            {
                swole.LogError($"Encountered exception while exporting flipped animation '{flippedName}'");
                swole.LogError(ex);
            }
            finally
            {
                Undo(); // restore the selected animation
            }
        }

        #endregion

        #endregion

        #region Mirror Pose
        /// <summary>
        /// Will append mirrored transform equivalents to the given list
        /// </summary>
        public static void MirrorPoseLR(UndoableEditAnimationSourceData editRecord, Transform root, List<Transform> transforms) => FlipPose(editRecord, root, transforms, false, true, true, false);
        public void MirrorPoseLR() => FlipPose(false, true, true, false);
        public void MirrorPoseLRSelected() => FlipPoseSelected(false, true, true, false); 

        /// <summary>
        /// Will append mirrored transform equivalents to the given list
        /// </summary>
        public static void MirrorPoseRL(UndoableEditAnimationSourceData editRecord, Transform root, List<Transform> transforms) => FlipPose(editRecord, root, transforms, true, false, true, false);
        public void MirrorPoseRL() => FlipPose(true, false, true, false);
        public void MirrorPoseRLSelected() => FlipPoseSelected(true, false, true, false);    
        #endregion

        #region Copy/Paste Pose
        protected readonly Dictionary<Transform, TransformState> clipboard_pose = new Dictionary<Transform, TransformState>();
        private static void CopyPose(List<Transform> transforms, Dictionary<Transform, TransformState> clipboard)
        {
            clipboard.Clear();
            if (transforms == null) return;
            foreach (var t in transforms) if (t != null) clipboard[t] = new TransformState(t, false);
        }
        public void CopyPose()
        {
            _tempTransforms2.Clear();
            GetAllAnimatingBones(_tempTransforms2); 

            CopyPose(_tempTransforms2, clipboard_pose);
        }
        public void CopyPoseSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            CopyPose(_tempTransforms2, clipboard_pose); 
        }
        private static void PastePose(UndoableEditAnimationSourceData editRecord, List<Transform> transforms, Dictionary<Transform, TransformState> clipboard)
        {
            if (transforms == null) return;
            foreach (var t in transforms) 
            {
                if (t != null && clipboard.TryGetValue(t, out var state)) 
                {
                    editRecord.SetOriginalPoseTransformState(t);
                    state.Apply(t, false);
                    editRecord.RecordPoseTransformState(t);
                }
            }
        }
        public void PasteGlobalPose()
        {
            _tempTransforms2.Clear();
            GetAllAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            PastePose(editRecord, _tempTransforms2, clipboard_pose);

            if (CanRecord) RecordPose(_tempTransforms2, false, true);
            CommitAnimationEditRecord();
        }
        public void PasteGlobalPoseSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            PastePose(editRecord, _tempTransforms2, clipboard_pose);

            if (CanRecord) RecordPose(_tempTransforms2, false, true);
            CommitAnimationEditRecord();
        }
        public void PasteLocalPose()
        {
            _tempTransforms2.Clear();
            GetAllAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            PastePose(editRecord, _tempTransforms2, clipboard_pose);

            if (CanRecord) RecordPose(_tempTransforms2, true, true);
            CommitAnimationEditRecord();
        }
        public void PasteLocalPoseSelected()
        {
            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            PastePose(editRecord, _tempTransforms2, clipboard_pose);

            if (CanRecord) RecordPose(_tempTransforms2, true, true);
            CommitAnimationEditRecord();
        }
        #endregion

        #region Force Linear Curves

        protected virtual void ForceLinearSelected(float time = -1)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            bool changed = false;
            if (source.rawAnimation.transformCurves != null)
            {
                foreach (var curve in source.rawAnimation.transformCurves)
                {
                    if (curve == null) continue;

                    string tName = curve.TransformName.AsID();

                    bool flag = true;
                    foreach(var t in _tempTransforms2)
                    {
                        if (t.name.AsID() == tName)
                        {
                            flag = false;
                            break;
                        }
                    }
                    if (flag) continue;

                    editRecord.SetOriginalRawTransformCurveState(curve);

                    changed = true;
                    if (time < 0) AnimationUtils.ForceLinear(curve, curveEditor); else AnimationUtils.ForceLinearAtFrame(timelineWindow.CalculateFrameAtTimelinePositionFloat(time), timelineWindow.CalculateFrameAtTimelinePositionFloat, curve, curveEditor);

                    editRecord.RecordRawTransformCurveEdit(curve);
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves(); 
            }

            CommitAnimationEditRecord();
        }
        protected virtual void ForceLinearGlobal(float time = -1)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            var editRecord = BeginNewAnimationEditRecord();

            bool changed = false;
            if (source.rawAnimation.transformCurves != null)
            {
                foreach (var curve in source.rawAnimation.transformCurves)
                {
                    if (curve == null) continue;

                    editRecord.SetOriginalRawTransformCurveState(curve);

                    changed = true;
                    if (time < 0) AnimationUtils.ForceLinear(curve, curveEditor); else AnimationUtils.ForceLinearAtFrame(timelineWindow.CalculateFrameAtTimelinePositionFloat(time), timelineWindow.CalculateFrameAtTimelinePositionFloat, curve, curveEditor);

                    editRecord.RecordRawTransformCurveEdit(curve);
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }

        public void ForceLinearCurvesSelected() => ForceLinearSelected(-1);
        public void ForceLinearCurvesGlobal() => ForceLinearGlobal(-1);

        public void ForceLinearKeysSelected() => ForceLinearSelected(PlaybackPosition);
        public void ForceLinearKeysGlobal() => ForceLinearGlobal(PlaybackPosition);

        #endregion

        #region Smooth Curves

        protected virtual void SmoothCurveKeysSelected(float time = -1)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            var editRecord = BeginNewAnimationEditRecord();

            bool changed = false;
            if (source.rawAnimation.transformCurves != null)
            {
                foreach (var curve in source.rawAnimation.transformCurves)
                {
                    if (curve == null) continue;

                    string tName = curve.TransformName.AsID();

                    bool flag = true;
                    foreach (var t in _tempTransforms2)
                    {
                        if (t.name.AsID() == tName)
                        {
                            flag = false;
                            break;
                        }
                    }
                    if (flag) continue;

                    editRecord.SetOriginalRawTransformCurveState(curve);

                    changed = true;
                    if (time < 0) AnimationUtils.ForceSmooth(curve, curveEditor); else AnimationUtils.ForceSmoothAtFrame(timelineWindow.CalculateFrameAtTimelinePositionFloat(time), timelineWindow.CalculateFrameAtTimelinePositionFloat, curve, curveEditor);

                    editRecord.RecordRawTransformCurveEdit(curve);
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }
        protected virtual void SmoothCurveKeysGlobal(float time = -1)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            var editRecord = BeginNewAnimationEditRecord();

            bool changed = false;
            if (source.rawAnimation.transformCurves != null)
            {
                foreach (var curve in source.rawAnimation.transformCurves)
                {
                    if (curve == null) continue;

                    editRecord.SetOriginalRawTransformCurveState(curve);

                    changed = true;
                    if (time < 0) AnimationUtils.ForceSmooth(curve, curveEditor); else AnimationUtils.ForceSmoothAtFrame(timelineWindow.CalculateFrameAtTimelinePositionFloat(time), timelineWindow.CalculateFrameAtTimelinePositionFloat, curve, curveEditor);

                    editRecord.RecordRawTransformCurveEdit(curve);
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }

        public void SmoothCurvesSelected() => SmoothCurveKeysSelected(-1);
        public void SmoothCurvesGlobal() => SmoothCurveKeysGlobal(-1);

        public void SmoothKeysSelected() => SmoothCurveKeysSelected(PlaybackPosition);
        public void SmoothKeysGlobal() => SmoothCurveKeysGlobal(PlaybackPosition);

        #endregion

        #region Rotations

        private static readonly List<float> tempFloats = new List<float>();

        public void RebuildQuaternions() => RebuildQuaternions(CurrentSource);
        public void RebuildQuaternions(AnimationSource source)
        {
            foreach (var info in source.rawAnimation.transformAnimationCurves)
            {
                if (info.infoMain.curveIndex < 0) continue;

                if (info.infoMain.isLinear)
                {
                    var curve = source.rawAnimation.transformLinearCurves[info.infoMain.curveIndex];
                    if (curve != null && curve.frames != null && curve.frames.Length > 1)
                    {
                        for(int a = 1; a < curve.frames.Length; a++)
                        {
                            var prevFrame = curve.frames[a - 1];
                            var frame = curve.frames[a];

                            frame.data.localRotation = Maths.EnsureQuaternionContinuity(prevFrame.data.localRotation, frame.data.localRotation);

                            curve.frames[a] = frame;
                        }
                    }
                }
                else
                {
                    var curve = source.rawAnimation.transformCurves[info.infoMain.curveIndex];
                    if (curve != null && (curve.localRotationCurveX != null || curve.localRotationCurveY != null || curve.localRotationCurveZ != null || curve.localRotationCurveW != null)) 
                    {
                        var curveX = curve.localRotationCurveX;//curve.localRotationCurveX == null ? null/*new EditableAnimationCurve(new AnimationCurveEditor.State() { keyframes = new AnimationCurveEditor.KeyframeStateRaw[] { new AnimationCurveEditor.KeyframeStateRaw() } })*/ : curve.localRotationCurveX.Duplicate();
                        var curveY = curve.localRotationCurveY;//curve.localRotationCurveY == null ? null/*new EditableAnimationCurve(new AnimationCurveEditor.State() { keyframes = new AnimationCurveEditor.KeyframeStateRaw[] { new AnimationCurveEditor.KeyframeStateRaw() } })*/ : curve.localRotationCurveY.Duplicate();
                        var curveZ = curve.localRotationCurveZ;//curve.localRotationCurveZ == null ? null/*new EditableAnimationCurve(new AnimationCurveEditor.State() { keyframes = new AnimationCurveEditor.KeyframeStateRaw[] { new AnimationCurveEditor.KeyframeStateRaw() } })*/ : curve.localRotationCurveZ.Duplicate();
                        var curveW = curve.localRotationCurveW;//curve.localRotationCurveW == null ? null/*new EditableAnimationCurve(new AnimationCurveEditor.State() { keyframes = new AnimationCurveEditor.KeyframeStateRaw[] { new AnimationCurveEditor.KeyframeStateRaw() { value = 1f } } })*/ : curve.localRotationCurveW.Duplicate();

                        tempFloats.Clear();
                        if (curveX != null && curveX.length > 0)
                        {
                            for (int a = 0; a < curveX.length; a++) if (!tempFloats.Contains(curveX[a].time)) tempFloats.Add(curveX[a].time);
                        }
                        if (curveY != null && curveY.length > 0)
                        {
                            for (int a = 0; a < curveY.length; a++) if (!tempFloats.Contains(curveY[a].time)) tempFloats.Add(curveY[a].time);
                        }
                        if (curveZ != null && curveZ.length > 0)
                        {
                            for (int a = 0; a < curveZ.length; a++) if (!tempFloats.Contains(curveZ[a].time)) tempFloats.Add(curveZ[a].time);
                        }
                        if (curveW != null && curveW.length > 0)
                        {
                            for (int a = 0; a < curveW.length; a++) if (!tempFloats.Contains(curveW[a].time)) tempFloats.Add(curveW[a].time);
                        }
                        tempFloats.Sort();

                        for(int a = 1; a < tempFloats.Count; a++)
                        {
                            var prevTime = tempFloats[a - 1];
                            var time = tempFloats[a];

                            Quaternion prevQuat = Quaternion.identity;
                            Quaternion quat = Quaternion.identity; 
                            if (curveX != null)
                            {
                                prevQuat.x = curveX.Evaluate(prevTime);
                                quat.x = curveX.Evaluate(time);
                            }
                            if (curveY != null)
                            {
                                prevQuat.y = curveY.Evaluate(prevTime);
                                quat.y = curveY.Evaluate(time);
                            }
                            if (curveZ != null)
                            {
                                prevQuat.z = curveZ.Evaluate(prevTime);
                                quat.z = curveZ.Evaluate(time);
                            }
                            if (curveW != null)
                            {
                                prevQuat.w = curveW.Evaluate(prevTime);
                                quat.w = curveW.Evaluate(time);
                            }

                            quat = Maths.EnsureQuaternionContinuity(prevQuat, quat);

                            if (curveX != null && curveX.HasKeyAtTime(time))
                            {
                                curveX.AddOrReplaceKey(time, quat.x);
                            }
                            if (curveY != null && curveY.HasKeyAtTime(time))
                            {
                                curveY.AddOrReplaceKey(time, quat.y);
                            }
                            if (curveZ != null && curveZ.HasKeyAtTime(time))
                            {
                                curveZ.AddOrReplaceKey(time, quat.z);
                            }
                            if (curveW != null && curveW.HasKeyAtTime(time))
                            {
                                curveW.AddOrReplaceKey(time, quat.w);
                            }
                        }

                        curve.localRotationCurveX = curveX;
                        curve.localRotationCurveY = curveY;
                        curve.localRotationCurveZ = curveZ;
                        curve.localRotationCurveW = curveW;
                    }
                }
            }

            source.MarkAsDirty();
        }

        #endregion

        #region Rebuild Base Curves

        public void RebuildBaseTransformCurvesSelected() => RebuildBaseTransformCurvesSelected(true, null);
        public virtual void RebuildBaseTransformCurvesSelected(bool record, UndoableEditAnimationSourceData editRecord = null)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null) return;

            var restPose = animatable.RestPose;
            if (restPose == null) return;

            _tempTransforms2.Clear();
            GetSelectedAnimatingBones(_tempTransforms2);

            editRecord = record && editRecord == null ? BeginNewAnimationEditRecord() : editRecord;

            bool changed = false;
            if (source.rawAnimation.transformAnimationCurves != null)
            {
                for (int i = 0; i < source.rawAnimation.transformAnimationCurves.Length; i++)
                {
                    var curveInfo = source.rawAnimation.transformAnimationCurves[i];
                    if (curveInfo.infoBase.curveIndex < 0 || (!curveInfo.infoBase.isLinear && source.rawAnimation.transformCurves == null) || (curveInfo.infoBase.isLinear && source.rawAnimation.transformLinearCurves == null)) continue;

                    ITransformCurve curve = curveInfo.infoBase.isLinear ? source.rawAnimation.transformLinearCurves[curveInfo.infoBase.curveIndex] : source.rawAnimation.transformCurves[curveInfo.infoBase.curveIndex];
                    if (curve == null) continue;

                    ITransformCurve mainCurve = curveInfo.infoMain.curveIndex >= 0 ? (curveInfo.infoMain.isLinear ? source.rawAnimation.transformLinearCurves[curveInfo.infoMain.curveIndex] : source.rawAnimation.transformCurves[curveInfo.infoMain.curveIndex]) : null;

                    string tName = curve.TransformName.AsID(); 

                    bool flag = true;
                    foreach (var t in _tempTransforms2)
                    {
                        if (t.name.AsID() == tName)
                        {
                            flag = false;
                            break;
                        }
                    }
                    if (flag) continue;

                    if (curveInfo.infoBase.isLinear)
                    {
                        var baseCurve = (TransformLinearCurve)curve;
                        if (baseCurve == null) continue;

                        if (ReferenceEquals(curve, mainCurve))  // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.transformLinearCurves = (TransformLinearCurve[])source.rawAnimation.transformLinearCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.transformLinearCurves.Length - 1;
                        }

                        if (record) editRecord.SetOriginalRawTransformLinearCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBaseTransformLinearCurve(baseCurve.TransformName, restPose);
                        baseCurve.frames = newBaseCurve.frames;
                        if (record) editRecord.RecordRawTransformLinearCurveEdit(baseCurve);
                        changed = true;
                    }
                    else
                    {
                        var baseCurve = (TransformCurve)curve;
                        if (baseCurve == null) continue;

                        if (ReferenceEquals(curve, mainCurve))  // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.transformCurves = (TransformCurve[])source.rawAnimation.transformCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.transformCurves.Length - 1;
                        }

                        if (record) editRecord.SetOriginalRawTransformCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBaseTransformCurve(baseCurve.TransformName, restPose);
                        baseCurve.preWrapMode = newBaseCurve.preWrapMode;
                        baseCurve.postWrapMode = newBaseCurve.postWrapMode;
                        baseCurve.localPositionCurveX = newBaseCurve.localPositionCurveX;
                        baseCurve.localPositionCurveY = newBaseCurve.localPositionCurveY;
                        baseCurve.localPositionCurveZ = newBaseCurve.localPositionCurveZ;
                        baseCurve.localRotationCurveX = newBaseCurve.localRotationCurveX;
                        baseCurve.localRotationCurveY = newBaseCurve.localRotationCurveY;
                        baseCurve.localRotationCurveZ = newBaseCurve.localRotationCurveZ;
                        baseCurve.localRotationCurveW = newBaseCurve.localRotationCurveW;
                        baseCurve.localScaleCurveX = newBaseCurve.localScaleCurveX;
                        baseCurve.localScaleCurveY = newBaseCurve.localScaleCurveY;
                        baseCurve.localScaleCurveZ = newBaseCurve.localScaleCurveZ;
                        if (record) editRecord.RecordRawTransformCurveEdit(baseCurve);
                        changed = true;
                    }

                    source.rawAnimation.transformAnimationCurves[i] = curveInfo;
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            if (record) CommitAnimationEditRecord();
        }

        public void RebuildBaseTransformCurvesGlobal() => RebuildBaseTransformCurvesGlobal(true, null);
        public virtual void RebuildBaseTransformCurvesGlobal(bool record, UndoableEditAnimationSourceData editRecord = null)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null) return;

            var restPose = animatable.RestPose;
            if (restPose == null) return;

            editRecord = record && editRecord == null ? BeginNewAnimationEditRecord() : editRecord;

            bool changed = false;
            if (source.rawAnimation.transformAnimationCurves != null)
            {
                for (int i = 0; i < source.rawAnimation.transformAnimationCurves.Length; i++)
                {
                    var curveInfo = source.rawAnimation.transformAnimationCurves[i];
                    if (curveInfo.infoBase.curveIndex < 0 || (!curveInfo.infoBase.isLinear && source.rawAnimation.transformCurves == null) || (curveInfo.infoBase.isLinear && source.rawAnimation.transformLinearCurves == null)) continue;

                    if (curveInfo.infoBase.isLinear)
                    {
                        var baseCurve = source.rawAnimation.transformLinearCurves[curveInfo.infoBase.curveIndex];
                        if (baseCurve == null) continue;

                        if (curveInfo.infoBase.isLinear == curveInfo.infoMain.isLinear && curveInfo.infoBase.curveIndex == curveInfo.infoMain.curveIndex) // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.transformLinearCurves = (TransformLinearCurve[])source.rawAnimation.transformLinearCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.transformLinearCurves.Length - 1;
                        }

                        if (record) editRecord.SetOriginalRawTransformLinearCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBaseTransformLinearCurve(baseCurve.TransformName, restPose);
                        baseCurve.frames = newBaseCurve.frames;
                        if (record) editRecord.RecordRawTransformLinearCurveEdit(baseCurve);
                        changed = true;
                    }
                    else
                    {
                        var baseCurve = source.rawAnimation.transformCurves[curveInfo.infoBase.curveIndex];
                        if (baseCurve == null) continue;

                        if (curveInfo.infoBase.isLinear == curveInfo.infoMain.isLinear && curveInfo.infoBase.curveIndex == curveInfo.infoMain.curveIndex) // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.transformCurves = (TransformCurve[])source.rawAnimation.transformCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.transformCurves.Length - 1;
                        }

                        if (record) editRecord.SetOriginalRawTransformCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBaseTransformCurve(baseCurve.TransformName, restPose);
                        baseCurve.preWrapMode = newBaseCurve.preWrapMode;
                        baseCurve.postWrapMode = newBaseCurve.postWrapMode;
                        baseCurve.localPositionCurveX = newBaseCurve.localPositionCurveX;
                        baseCurve.localPositionCurveY = newBaseCurve.localPositionCurveY;
                        baseCurve.localPositionCurveZ = newBaseCurve.localPositionCurveZ;
                        baseCurve.localRotationCurveX = newBaseCurve.localRotationCurveX;
                        baseCurve.localRotationCurveY = newBaseCurve.localRotationCurveY;
                        baseCurve.localRotationCurveZ = newBaseCurve.localRotationCurveZ;
                        baseCurve.localRotationCurveW = newBaseCurve.localRotationCurveW;
                        baseCurve.localScaleCurveX = newBaseCurve.localScaleCurveX;
                        baseCurve.localScaleCurveY = newBaseCurve.localScaleCurveY;
                        baseCurve.localScaleCurveZ = newBaseCurve.localScaleCurveZ;
                        if (record) editRecord.RecordRawTransformCurveEdit(baseCurve);
                        changed = true;
                    }

                    source.rawAnimation.transformAnimationCurves[i] = curveInfo;
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            if (record) CommitAnimationEditRecord(); 
        }

        public void RebuildBasePropertyCurves() => RebuildBasePropertyCurves(true, null);
        public virtual void RebuildBasePropertyCurves(bool record, UndoableEditAnimationSourceData editRecord = null)
        {
            var source = CurrentSource;
            if (source == null || source.rawAnimation == null) return;

            var animatable = ActiveAnimatable;
            if (animatable == null) return;

            var restPose = animatable.RestPose;
            if (restPose == null) return;

            editRecord = record && editRecord == null ? BeginNewAnimationEditRecord() : editRecord;

            bool changed = false;
            if (source.rawAnimation.propertyAnimationCurves != null)
            {
                for (int i = 0; i < source.rawAnimation.propertyAnimationCurves.Length; i++)
                {
                    var curveInfo = source.rawAnimation.propertyAnimationCurves[i];
                    if (curveInfo.infoBase.curveIndex < 0 || (!curveInfo.infoBase.isLinear && source.rawAnimation.propertyCurves == null) || (curveInfo.infoBase.isLinear && source.rawAnimation.propertyLinearCurves == null)) continue;

                    if (curveInfo.infoBase.isLinear)
                    {
                        var baseCurve = source.rawAnimation.propertyLinearCurves[curveInfo.infoBase.curveIndex];
                        if (baseCurve == null) continue;

                        if (curveInfo.infoBase.isLinear == curveInfo.infoMain.isLinear && curveInfo.infoBase.curveIndex == curveInfo.infoMain.curveIndex) // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.propertyLinearCurves = (PropertyLinearCurve[])source.rawAnimation.propertyLinearCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.propertyLinearCurves.Length - 1;
                        }

                        if (record) editRecord.SetOriginalRawPropertyLinearCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBasePropertyLinearCurve(baseCurve.PropertyString, restPose);
                        baseCurve.frames = newBaseCurve.frames;
                        if (record) editRecord.RecordRawPropertyLinearCurveEdit(baseCurve);
                        changed = true;
                    }
                    else
                    {
                        var baseCurve = source.rawAnimation.propertyCurves[curveInfo.infoBase.curveIndex];
                        if (baseCurve == null) continue;

                        if (curveInfo.infoBase.isLinear == curveInfo.infoMain.isLinear && curveInfo.infoBase.curveIndex == curveInfo.infoMain.curveIndex) // make sure base curve is its own curve
                        {
                            baseCurve = baseCurve.Duplicate();
                            source.rawAnimation.propertyCurves = (PropertyCurve[])source.rawAnimation.propertyCurves.Add(baseCurve);
                            curveInfo.infoBase.curveIndex = source.rawAnimation.propertyCurves.Length - 1; 
                        }

                        if (record) editRecord.SetOriginalRawPropertyCurveState(baseCurve);
                        var newBaseCurve = AnimationUtils.GetNewBasePropertyCurve(baseCurve.PropertyString, restPose);
                        baseCurve.preWrapMode = newBaseCurve.preWrapMode;
                        baseCurve.postWrapMode = newBaseCurve.postWrapMode;
                        baseCurve.propertyValueCurve = newBaseCurve.propertyValueCurve;
                        if (record) editRecord.RecordRawPropertyCurveEdit(baseCurve);
                        changed = true;
                    }

                    source.rawAnimation.propertyAnimationCurves[i] = curveInfo;
                }
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            if (record) CommitAnimationEditRecord();
        }

        public void RebuildAllBaseCurves() => RebuildAllBaseCurves(true, null);
        public virtual void RebuildAllBaseCurves(bool record, UndoableEditAnimationSourceData editRecord = null)
        {
            editRecord = record && editRecord == null ? BeginNewAnimationEditRecord() : editRecord;

            RebuildBaseTransformCurvesGlobal(record, editRecord); 
            RebuildBasePropertyCurves(record, editRecord);

            if (record) CommitAnimationEditRecord();
        }

        #endregion

        #region Offset/Rotate Animation

        /// <summary>
        /// Determines which aspects (if any) of the root bone itself are affected by an OffsetAnimation call.
        /// Whenever an aspect is NOT included for the root, that aspect is instead applied to the root's top level children.
        /// </summary>
        public enum RootRotationBehaviour
        {
            /// <summary>
            /// Neither the root's position nor rotation curves are touched - both are applied to the root's top level children instead.
            /// </summary>
            None,
            /// <summary>
            /// The root owns position (translated in place); its rotation curve is untouched and applied to its children instead.
            /// The root's existing position curve data is NOT rotated.
            /// </summary>
            Position,
            /// <summary>
            /// Same as <see cref="Position"/>, except the root's existing position curve data is also rotated in place,
            /// without affecting the root's own rotation curve.
            /// </summary>
            PositionRotated,
            /// <summary>
            /// The root owns position (translated in place) and its existing position curve data is also rotated in place,
            /// without affecting the root's own rotation curve.
            /// </summary>
            PositionOffsetAndRotated,
            /// <summary>
            /// The root owns rotation (rotated in place); its position curve is untouched and applied to its children instead.
            /// </summary>
            Rotation,
            /// <summary>
            /// The root owns both position and rotation - both curves are rotated/translated in place and none of it is applied to its children.
            /// </summary>
            PositionRotation
        }

        public void OffsetAnimation(Vector3 worldOffset, Quaternion worldRotation, RootRotationBehaviour rootBehaviour = RootRotationBehaviour.None)
        {
            OffsetAnimation(ActiveAnimator, CurrentSource, worldOffset, worldRotation, rootBehaviour);
        }
        public void OffsetAnimation(CustomAnimator animator, AnimationSource source, Vector3 worldOffset, Quaternion worldRotation, RootRotationBehaviour rootBehaviour = RootRotationBehaviour.None)
        {
            if (animator == null || source == null || source.rawAnimation == null) return;

            Transform rootBone = animator.RootBoneUnity;
            if (rootBone == null) return;

            Pause();

            bool rootIncludesPosition = rootBehaviour == RootRotationBehaviour.Position || rootBehaviour == RootRotationBehaviour.PositionOffsetAndRotated || rootBehaviour == RootRotationBehaviour.PositionRotation;
            bool rootIncludesRotation = rootBehaviour == RootRotationBehaviour.Rotation || rootBehaviour == RootRotationBehaviour.PositionRotation;
            // When the root only owns position, its existing position curve data can still be rotated in place (without
            // affecting its rotation curve) by using RootRotationBehaviour.PositionRotated instead of Position.
            bool rootRotatesPositionData = rootIncludesRotation || rootBehaviour == RootRotationBehaviour.PositionRotated || rootBehaviour == RootRotationBehaviour.PositionOffsetAndRotated;

            // If the root's rotation is affected by this operation but its position is not, the root will end up rotated
            // in place. Since the root's children are parented to it, their world positions would otherwise shift with it -
            // so the world offset applied to the children needs to be corrected by rotating it by the inverse of the
            // rotation being applied to the root.
            Vector3 childWorldOffset = (rootIncludesRotation && !rootIncludesPosition) ? (Quaternion.Inverse(worldRotation) * worldOffset) : worldOffset;

            var animatable = ActiveAnimatable;
            var restPose = animatable == null ? null : animatable.RestPose;

            // Bones that are not covered by the root itself (position and/or rotation) have those respective aspects
            // applied to the root's top level children instead.
            bool anyRootAspectExcluded = !rootIncludesPosition || !rootIncludesRotation;

            List<Transform> boneTargets = new List<Transform>();
            if (rootIncludesPosition || rootIncludesRotation || rootRotatesPositionData)
            {
                boneTargets.Add(rootBone);
            }
            
            if (!rootIncludesPosition && !rootIncludesRotation)
            {
                for (int a = 0; a < rootBone.childCount; a++)
                {
                    var b = rootBone.GetChild(a);
                    if (boneTargets.Contains(b)) continue;

                    boneTargets.Add(b);
                }

                var bones_ = animator.Bones;
                if (bones_.ikBones != null)
                {
                    foreach(var ik in bones_.ikBones)
                    {
                        if (ik == null || ik.boneIndex < 0) continue;

                        var bone = UnityEngineHook.AsUnityTransform(animator.GetBone(ik.boneIndex));
                        if (boneTargets.Contains(bone)) continue;

                        boneTargets.Add(bone); 
                    }
                }
            }

            var editRecord = BeginNewAnimationEditRecord();

            bool changed = false;

            // The parent of the root bone is a real (non-animated) transform - its current world rotation is used as the
            // "to world" rotation basis for the root bone itself.
            Quaternion rootParentWorldRotation = rootBone.parent == null ? Quaternion.identity : rootBone.parent.rotation;

            // When operating on the root's top level children, each child's parent (the root bone) is itself animated, so
            // its world rotation needs to be resolved per-sample-time from the root's animation data (falling back to the
            // rest pose) composed with the root's parent's real world rotation.
            TransformCurve rootCurveForSampling = null;
            Quaternion rootDefaultRotation = Quaternion.identity;
            if (anyRootAspectExcluded)
            {
                source.rawAnimation.TryGetTransformCurve(rootBone.name, out rootCurveForSampling);
                var rootRestFrame = AnimationUtils.GetPoseTransformFrame(rootBone.name, restPose);
                rootDefaultRotation = rootRestFrame == null ? Quaternion.identity : (Quaternion)rootRestFrame.data.localRotation;
            }

            Quaternion SampleRootLocalRotation(float time)
            {
                if (rootCurveForSampling == null) return rootDefaultRotation;

                Quaternion rot = Quaternion.identity;
                rot.x = (rootCurveForSampling.localRotationCurveX != null && rootCurveForSampling.localRotationCurveX.length > 0) ? rootCurveForSampling.localRotationCurveX.Evaluate(time) : rootDefaultRotation.x;
                rot.y = (rootCurveForSampling.localRotationCurveY != null && rootCurveForSampling.localRotationCurveY.length > 0) ? rootCurveForSampling.localRotationCurveY.Evaluate(time) : rootDefaultRotation.y;
                rot.z = (rootCurveForSampling.localRotationCurveZ != null && rootCurveForSampling.localRotationCurveZ.length > 0) ? rootCurveForSampling.localRotationCurveZ.Evaluate(time) : rootDefaultRotation.z;
                rot.w = (rootCurveForSampling.localRotationCurveW != null && rootCurveForSampling.localRotationCurveW.length > 0) ? rootCurveForSampling.localRotationCurveW.Evaluate(time) : rootDefaultRotation.w;
                return rot;
            }

            // Resolves the world rotation of the bone's parent at a given time - used to convert the bone's local
            // rotation/position data into world space (and back) around the correct pivot.
            Quaternion GetParentWorldRotation(bool isRoot, float time)
            {
                if (isRoot) return rootParentWorldRotation; // processing the root bone itself
                return rootParentWorldRotation * SampleRootLocalRotation(time); // processing a top level child of the root
            } 

            void ApplyOffsetToCurveGroup(ref EditableAnimationCurve curveX, ref EditableAnimationCurve curveY, ref EditableAnimationCurve curveZ, ref EditableAnimationCurve curveW, bool isRotation, bool rotate, bool isRoot, Vector3 offset, Vector3 defaultPosition, Quaternion defaultRotation, bool isInRootHierarchy, Quaternion customParentRotation)
            {
                bool hasAnyKeyframes = (curveX != null && curveX.length > 0) || (curveY != null && curveY.length > 0) || (curveZ != null && curveZ.length > 0) || (isRotation && curveW != null && curveW.length > 0);

                // If none of the sub-curves have keyframes, create a single keyframe at time zero using the rest pose value with the offset/rotation applied
                if (!hasAnyKeyframes)
                {
                    Quaternion parentWorldRotation = isInRootHierarchy ? GetParentWorldRotation(isRoot, 0f) : customParentRotation;
                    Quaternion invParentWorldRotation = Quaternion.Inverse(parentWorldRotation);

                    if (isRotation)
                    {
                        Quaternion worldRot = parentWorldRotation * defaultRotation;
                        Quaternion resultWorld = rotate ? (worldRotation * worldRot) : worldRot;
                        Quaternion result = invParentWorldRotation * resultWorld;

                        if (curveX == null) curveX = new EditableAnimationCurve();
                        if (curveY == null) curveY = new EditableAnimationCurve();
                        if (curveZ == null) curveZ = new EditableAnimationCurve();
                        if (curveW == null) curveW = new EditableAnimationCurve();

                        curveX.AddKey(0, result.x);
                        curveY.AddKey(0, result.y);
                        curveZ.AddKey(0, result.z);
                        curveW.AddKey(0, result.w);
                    }
                    else
                    {
                        Vector3 worldPos = parentWorldRotation * defaultPosition;
                        Vector3 resultWorld = (rotate ? (worldRotation * worldPos) : worldPos) + offset;
                        Vector3 result = invParentWorldRotation * resultWorld;

                        if (curveX == null) curveX = new EditableAnimationCurve();
                        if (curveY == null) curveY = new EditableAnimationCurve();
                        if (curveZ == null) curveZ = new EditableAnimationCurve();

                        curveX.AddKey(0, result.x);
                        curveY.AddKey(0, result.y);
                        curveZ.AddKey(0, result.z);
                    }

                    changed = true;
                    return;
                } 

                // Gather union of keyframe times across all sub-curves in this group
                HashSet<float> times = new HashSet<float>();
                void CollectTimes(EditableAnimationCurve curve)
                {
                    if (curve == null) return;
                    for (int a = 0; a < curve.length; a++) times.Add(curve[a].time);
                }
                CollectTimes(curveX);
                CollectTimes(curveY);
                CollectTimes(curveZ);
                if (isRotation) CollectTimes(curveW);

                float SampleOrDefault(EditableAnimationCurve curve, float time, float defaultValue) => (curve != null && curve.length > 0) ? curve.Evaluate(time) : defaultValue;

                foreach (var time in times)
                {
                    Quaternion parentWorldRotation = isInRootHierarchy ? GetParentWorldRotation(isRoot, time) : customParentRotation;
                    Quaternion invParentWorldRotation = Quaternion.Inverse(parentWorldRotation);

                    if (isRotation)
                    {
                        Quaternion localRot = Quaternion.identity;
                        localRot.x = SampleOrDefault(curveX, time, defaultRotation.x);
                        localRot.y = SampleOrDefault(curveY, time, defaultRotation.y);
                        localRot.z = SampleOrDefault(curveZ, time, defaultRotation.z);
                        localRot.w = SampleOrDefault(curveW, time, defaultRotation.w);

                        Quaternion worldRot = parentWorldRotation * localRot;
                        Quaternion resultWorld = rotate ? (worldRotation * worldRot) : worldRot;
                        Quaternion result = invParentWorldRotation * resultWorld;

                        if (curveX != null && curveX.HasKeyAtTime(time)) { curveX.AddOrReplaceKey(time, result.x, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                        if (curveY != null && curveY.HasKeyAtTime(time)) { curveY.AddOrReplaceKey(time, result.y, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                        if (curveZ != null && curveZ.HasKeyAtTime(time)) { curveZ.AddOrReplaceKey(time, result.z, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                        if (curveW != null && curveW.HasKeyAtTime(time)) { curveW.AddOrReplaceKey(time, result.w, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                    }
                    else
                    {
                        Vector3 localPos = new Vector3(SampleOrDefault(curveX, time, defaultPosition.x), SampleOrDefault(curveY, time, defaultPosition.y), SampleOrDefault(curveZ, time, defaultPosition.z));

                        Vector3 worldPos = parentWorldRotation * localPos;
                        Vector3 resultWorld = (rotate ? (worldRotation * worldPos) : worldPos) + offset;
                        Vector3 result = invParentWorldRotation * resultWorld;

                        if (curveX != null && curveX.HasKeyAtTime(time)) { curveX.AddOrReplaceKey(time, result.x, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                        if (curveY != null && curveY.HasKeyAtTime(time)) { curveY.AddOrReplaceKey(time, result.y, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                        if (curveZ != null && curveZ.HasKeyAtTime(time)) { curveZ.AddOrReplaceKey(time, result.z, false, false, 0, AnimationUtils.InsertAutoSmoothBehaviour.LinearIfNew); changed = true; }
                    }
                }
            }

            foreach (var bone in boneTargets)
            {
                if (bone == null || (!animator.avatar.IsPoseableBone(bone.name, animator.FindBoneTransform) && !animator.avatar.IsIkBone(bone.name))) continue; 

                bool isRoot = ReferenceEquals(bone, rootBone);
                // If the root includes rotation, the root itself is rotated; otherwise its children are rotated instead.
                bool rotateRotationOfThisBone = isRoot ? rootIncludesRotation : !rootIncludesRotation;
                // The root's position curve data can be rotated independently of its rotation curve data via
                // RootRotationBehaviour.PositionRotated - it lets the recorded position values be spun in place without
                // touching the root's own rotation curve.
                bool rotatePositionOfThisBone = isRoot ? rootRotatesPositionData : !rootIncludesRotation; 
                // If the root includes position, the root itself is offset; otherwise its children are offset instead.
                Vector3 offsetForThisBone = isRoot ? (rootIncludesPosition ? worldOffset : Vector3.zero) : (!rootIncludesPosition ? childWorldOffset : Vector3.zero); 

                AnimationUtils.GetOrCreateTransformCurve(out ITransformCurve mainCurveIface, bone.name, source.rawAnimation, restPose);
                if (!(mainCurveIface is TransformCurve curve)) continue; // linear (frame-based) curves are not supported by this operation

                editRecord.SetOriginalRawTransformCurveState(curve);

                var restFrame = AnimationUtils.GetPoseTransformFrame(bone.name, restPose);
                Vector3 defaultPosition = restFrame == null ? Vector3.zero : (Vector3)restFrame.data.localPosition;
                Quaternion defaultRotation = restFrame == null ? Quaternion.identity : (Quaternion)restFrame.data.localRotation;  

                //if (rotateRotationOfThisBone) Debug.Log($"Rotating the rotation of bone {bone.name}");    
                var curveRotX = curve.localRotationCurveX;
                var curveRotY = curve.localRotationCurveY;
                var curveRotZ = curve.localRotationCurveZ;
                var curveRotW = curve.localRotationCurveW;
                ApplyOffsetToCurveGroup(ref curveRotX, ref curveRotY, ref curveRotZ, ref curveRotW, true, rotateRotationOfThisBone, isRoot, Vector3.zero, defaultPosition, defaultRotation, isRoot || ReferenceEquals(bone.parent, rootBone), bone.parent.rotation);
                curve.localRotationCurveX = curveRotX;
                curve.localRotationCurveY = curveRotY;
                curve.localRotationCurveZ = curveRotZ;
                curve.localRotationCurveW = curveRotW; 

                //if (rotatePositionOfThisBone) Debug.Log($"Rotating the position of bone {bone.name}");
                var curvePosX = curve.localPositionCurveX;
                var curvePosY = curve.localPositionCurveY;
                var curvePosZ = curve.localPositionCurveZ;
                EditableAnimationCurve unusedW = null;
                ApplyOffsetToCurveGroup(ref curvePosX, ref curvePosY, ref curvePosZ, ref unusedW, false, rotatePositionOfThisBone, isRoot, offsetForThisBone, defaultPosition, defaultRotation, isRoot || ReferenceEquals(bone.parent, rootBone), bone.parent.rotation);  
                curve.localPositionCurveX = curvePosX;
                curve.localPositionCurveY = curvePosY;
                curve.localPositionCurveZ = curvePosZ;

                curve.RefreshCachedLength(source.rawAnimation.framesPerSecond);

                editRecord.RecordRawTransformCurveEdit(curve);
            }

            if (changed)
            {
                source.MarkAsDirty();
                RedrawAllCurves();
            }

            CommitAnimationEditRecord();
        }

        #endregion

        #endregion

    }
}

#endif
