using System;
using Microsoft.JSInterop;
using Microsoft.Xna.Framework;

namespace Gmtk2026.Web.Pages
{
    // Code-behind for the canvas page. The JS in index.html calls initRenderJS once the canvas exists,
    // then drives a requestAnimationFrame loop that invokes TickDotNet every frame. The Game is built
    // lazily on the first tick (the GL context is ready by then) and Tick()ed thereafter.
    public partial class Index
    {
        private Game _game;

        [Microsoft.AspNetCore.Components.Inject]
        private Microsoft.AspNetCore.Components.NavigationManager Navigation { get; set; }

        protected override void OnAfterRender(bool firstRender)
        {
            base.OnAfterRender(firstRender);
            if (firstRender)
                JsRuntime.InvokeAsync<object>("initRenderJS", DotNetObjectReference.Create(this));
        }

        [JSInvokable]
        public void TickDotNet()
        {
            if (_game == null)
            {
                // The query string is this platform's environment (WebPlatformServices.SetEnvironment):
                // must land BEFORE GameRoot's Initialize reads MONODREAMS_* switches.
                WebPlatformServices.SetEnvironment(Navigation.Uri);
                _game = new WebGame();
                _game.Run();
            }
            _game.Tick();
        }
    }
}
