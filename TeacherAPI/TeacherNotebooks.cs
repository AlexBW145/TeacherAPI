using HarmonyLib;
using MTM101BaldAPI;
using MTM101BaldAPI.Components;
using MTM101BaldAPI.Components.Animation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace TeacherAPI
{
    [Serializable]
    public class WeightedTeacherNotebook : WeightedSelection<Teacher>
    {
        public SpriteAnimation[] sprites;
        public SoundObject sound;

        public WeightedTeacherNotebook(Teacher teacher)
        {
            selection = teacher;
            weight = 1;
        }
        public WeightedTeacherNotebook Weight(int weight)
        {
            this.weight = weight;
            return this;
        }
        public WeightedTeacherNotebook Sprite(params Sprite[] sprites)
        {
            List<SpriteAnimation> asList = new();
            foreach (var sprite in sprites)
                asList.Add(new SpriteAnimation(0, [sprite]));
            this.sprites = asList.ToArray();
            return this;
        }
        public WeightedTeacherNotebook Sprite(params SpriteAnimation[] sprites)
        {
            this.sprites = sprites;
            return this;
        }
        public WeightedTeacherNotebook CollectSound(SoundObject sound)
        {
            this.sound = sound;
            return this;
        }
        public static WeightedTeacherNotebook GetRandom(WeightedTeacherNotebook[] weighteds, System.Random rng)
        {
            var i = ControlledRandomIndex(weighteds, rng);
            return weighteds[i];
        }
    }
    internal class TeacherNotebook : MonoBehaviour
    {
        public Character character;
        private SpriteAnimation[] sprites;
        public EnvironmentController ec;
        public TeacherManager teacherMan;
        private static readonly FieldInfo 
        _spriteRenderer = AccessTools.Field(typeof(Notebook), "spriteRenderer"),
        _animator = AccessTools.Field(typeof(Notebook), "animator");
        private CustomSpriteRendererAnimator spriteAnimator;

        internal void Initialize(EnvironmentController ec)
        {
            if (teacherMan != null) return;
            teacherMan = ec.gameObject.GetComponent<TeacherManager>();
            this.ec = ec;

            var teacherPool = teacherMan.assistingTeachersPrefabs
                .OfType<Teacher>()
                .Select(t => t.GetTeacherNotebookWeight())
                .AddItem(teacherMan.MainTeacherPrefab.GetTeacherNotebookWeight());

            teacherMan.MaxTeachersNotebooks.TryGetValue(teacherMan.MainTeacherPrefab.Character, out int mainTeacherMaxNotebooks);
            
            // The first TeacherNotebook to initialize will always be for the main teacher (or else softlock)
            var randomTeacher = mainTeacherMaxNotebooks <= 0
                ? teacherMan.MainTeacherPrefab.GetTeacherNotebookWeight()
                : WeightedTeacherNotebook.GetRandom(teacherPool.ToArray(), teacherMan.controlledRng);
            character = randomTeacher.selection.Character;
            sprites = randomTeacher.sprites?.ToArray();

            var notebook = GetComponent<Notebook>();
            if (sprites != null)
            {
                var animator = _animator.GetValue(notebook) as Animator;
                animator.enabled = false;
                spriteAnimator = gameObject.GetOrAddComponent<CustomSpriteRendererAnimator>();
                spriteAnimator.renderer = _spriteRenderer.GetValue(notebook) as SpriteRenderer;
                for (int i = 0; i < sprites.Length; i++)
                    spriteAnimator.AddAnimation($"NotebookCustomTeacherAPI_{i}", sprites[i]);
                SetNotebookTexture();
            }
            if (randomTeacher.sound != null)
                notebook.audPickup = randomTeacher.sound;
            //audMan = gameObject.AddComponent<PropagatedAudioManager>();

            teacherMan.MaxTeachersNotebooks.TryGetValue(character, out int maxNotebooks);
            teacherMan.MaxTeachersNotebooks[character] = maxNotebooks + 1;
        }
        internal void SetNotebookTexture()
        {
            if (sprites != null && spriteAnimator != null)
            {
                var index = teacherMan.controlledRng.Next(sprites.Length);
                SpriteRenderer sprite = _spriteRenderer.GetValue(GetComponent<Notebook>()) as SpriteRenderer;
                sprite.sprite = sprites[index].frames.First().value;
                spriteAnimator.SetDefaultAnimation($"NotebookCustomTeacherAPI_{index}", 1f, true);
            }
        }
        internal void OnCollect()
        {
            teacherMan.CurrentTeachersNotebooks.TryGetValue(character, out int currentNotebooks);
            teacherMan.CurrentTeachersNotebooks[character] = currentNotebooks + 1;

            teacherMan.MaxTeachersNotebooks.TryGetValue(character, out int maxNotebooks);

            // Oh my god, am I drunk ?
            teacherMan.spawnedTeachers.DoIf(t => t.Character == character, t =>
            {
                t.behaviorStateMachine.CurrentState.AsTeacherState(e => e.NotebookCollected(currentNotebooks + 1, maxNotebooks));
                t.GetAngry(BaseGameManager.Instance.NotebookAngerVal);
            });
        }

        internal static void RefreshNotebookText()
        {
            if (TeacherManager.DefaultBaldiEnabled || TeacherManager.Instance == null) return;
            var teacherMan = TeacherManager.Instance;
            var teachers = new Teacher[] {}
                .AddItem(teacherMan.MainTeacherPrefab)
                .Concat(teacherMan.assistingTeachersPrefabs);
            
            if (teachers.Count() > 0 && EndlessGameManager.Instance == null)
            {
                var notebookText = "";
                foreach (var teacher in teachers)
                {
                    teacherMan.CurrentTeachersNotebooks.TryGetValue(teacher.Character, out int currentNotebooks);
                    teacherMan.MaxTeachersNotebooks.TryGetValue(teacher.Character, out int maxNotebooks);
                    if (maxNotebooks == 0 && currentNotebooks == 0) continue;
                    notebookText = notebookText + teacher.GetNotebooksText(
                            $"{currentNotebooks}/{maxNotebooks}"
                    ) + '\n';
                }
                CoreGameManager.Instance.GetHud(0).gameObject.GetComponent<RectTransform>().sizeDelta = new Vector2(800, 200);
                CoreGameManager.Instance.GetHud(0).UpdateNotebookText(0, notebookText, true);
            }
        }
    }

    [HarmonyPatch(typeof(Activity), nameof(Activity.SetNotebook))]
    internal static class AttachTeacherNotebookToActivity
    {
        internal static void Postfix(Activity __instance, Notebook val)
        {
            if (TeacherManager.DefaultBaldiEnabled || TeacherManager.Instance == null) return;
            if (__instance.gameObject.GetComponent<TeacherNotebook>() != null) return;
            var teacherNotebook = val.gameObject.GetOrAddComponent<TeacherNotebook>();
            teacherNotebook.Initialize(__instance.room.ec);
        }
    }

    // Fixes the texture of the notebook being overwritten by defaults when spawning from math machine
    [HarmonyPatch(typeof(Notebook), "Start")]
    internal static class SetNotebookTextureOnStart 
    {
        internal static void Postfix(Notebook __instance)
        {
            if (TeacherManager.DefaultBaldiEnabled || TeacherManager.Instance == null) return;
            var teacherNotebook = __instance.gameObject.GetComponent<TeacherNotebook>();
            teacherNotebook?.SetNotebookTexture();
        }
    }


    [HarmonyPatch(typeof(BaseGameManager), nameof(BaseGameManager.CollectNotebook))]
    internal static class CollectTeacherNotebook
    {
        internal static void Postfix(Notebook notebook)
        {
            if (TeacherManager.DefaultBaldiEnabled || TeacherManager.Instance == null) return;
            var teacherNotebook = notebook.gameObject.GetComponent<TeacherNotebook>();
            teacherNotebook.OnCollect();
            //TeacherNotebook.RefreshNotebookText(); // Maybe possible to remove that
        }
    }

    [HarmonyPatch(typeof(MainGameManager), nameof(MainGameManager.CollectNotebooks))]
    [HarmonyPriority(Priority.Last)] // Let mods that adds "#/n Elevators" overwrite this.
    internal static class MainNotebooksText
    {
        internal static void Postfix(MainGameManager __instance)
        {
            //TeacherNotebook.RefreshNotebookText();
        }
    }

}