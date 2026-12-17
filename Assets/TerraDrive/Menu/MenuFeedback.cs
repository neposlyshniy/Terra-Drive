using UnityEngine;

namespace TerraDrive.Game
{
    internal sealed class MenuFeedback
    {
        private const string ResourcePath = "TerraDrive/Menu/";
        private readonly AudioSource source;
        private readonly AudioClip move, confirm;
        private int lastConfirmationFrame = -1;
        public MenuFeedback(Transform owner)
        {
            move = Resources.Load<AudioClip>(ResourcePath + "Selection");
            confirm = Resources.Load<AudioClip>(ResourcePath + "Confirmation");
            source = Object.Instantiate(Resources.Load<AudioSource>("Effects/Menu"), owner, false);
            source.name = "Menu Sound";
            source.volume = GameAudioLevels.Interface;
        }

        public void Navigate()
        {
            if (move != null && lastConfirmationFrame != Time.frameCount)
            {
                source.PlayOneShot(move, .14f);
            }
        }

        public void ApplyVolume() => source.volume = GameAudioLevels.Interface;
        public void Confirm()
        {
            if (confirm == null || lastConfirmationFrame == Time.frameCount)
            {
                return;
            }
            lastConfirmationFrame = Time.frameCount;
            source.PlayOneShot(confirm, .24f);
        }
    }
}
