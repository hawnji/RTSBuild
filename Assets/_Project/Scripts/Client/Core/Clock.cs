using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// The time the client runs on. Normally that is real time, so that nothing slows down with Unity's time scale. While a
    /// trailer is filmed it is the time of the film, however long a picture takes to save.
    /// </summary>
    public static class Clock
    {
        public static bool Filming;
        public static float Now => Filming ? Time.time : Time.unscaledTime;
        public static float Delta => Filming ? Time.deltaTime : Time.unscaledDeltaTime;
    }
}
