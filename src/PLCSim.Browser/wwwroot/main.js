import { dotnet } from './_framework/dotnet.js'

const runtime = await dotnet
  .withApplicationArguments(...[])
  .create();

// The buzzer's tone (BrowserSpeaker), made when it is first needed.
let audio = null;
let tone = null;

// Local storage for the project kept between visits (BrowserWorkStore). Storage can be full or blocked (some private
// windows), so a refused write returns false instead of failing.
runtime.setModuleImports('main.js', {
  storage: {
    get: (key) => {
      try { return localStorage.getItem(key); } catch { return null; }
    },
    set: (key, value) => {
      try { localStorage.setItem(key, value); return true; } catch { return false; }
    },
  },
  buzzer: {
    start: () => {
      audio ??= new AudioContext();
      audio.resume();
      tone?.stop();
      const volume = audio.createGain();
      volume.gain.value = 0.1;
      volume.connect(audio.destination);
      tone = audio.createOscillator();
      tone.type = 'square';
      tone.frequency.value = 2205;
      tone.connect(volume);
      tone.start();
    },
    stop: () => {
      tone?.stop();
      tone = null;
    },
  },
});

await runtime.runMain();
