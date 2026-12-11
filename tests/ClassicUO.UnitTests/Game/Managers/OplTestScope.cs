using System;
using System.Collections.Generic;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;

namespace ClassicUO.UnitTests.Game.Managers
{
    /// <summary>
    /// What a test of the label merger plants and restores: a pinned <see cref="Time.Ticks"/>, a
    /// profile with the merger on, and the OPL event heard by the test alone. The event is
    /// process-wide, and every World ever built subscribes a handler that wants the main thread,
    /// which a test thread is not.
    /// </summary>
    internal sealed class OplTestScope : IDisposable
    {
        private static readonly FieldInfo OplHandlers = typeof(EventSink).GetField(
            "OPLOnReceive", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly object _handlersBefore;
        private readonly uint _ticksBefore = Time.Ticks;
        private readonly Profile _profileBefore = ProfileManager.CurrentProfile;

        public World World { get; } = new();
        public List<OPLEventArgs> Events { get; } = new();

        public OplTestScope()
        {
            Client.UnitTestingActive = true;
            Time.Ticks = 10_000;
            SetProfile(new Profile { MergeSingleClickIntoTooltip = true });

            _handlersBefore = OplHandlers.GetValue(null);
            OplHandlers.SetValue(null, null);
            EventSink.OPLOnReceive += (_, e) => Events.Add(e);
        }

        public void Dispose()
        {
            OplHandlers.SetValue(null, _handlersBefore);
            Time.Ticks = _ticksBefore;
            SetProfile(_profileBefore);
        }

        private static void SetProfile(Profile profile) =>
            typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile), BindingFlags.Public | BindingFlags.Static)
                .SetValue(null, profile);
    }
}
