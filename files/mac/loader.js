// Decrade's Hotbar Macro.app: loads the engine from inside the app (Contents/Resources/hotbar/engine.js).
// The engine's own run/idle/quit/reopen handlers replace these once it is loaded.
ObjC.import('Foundation');
function run(argv) {
  const p = ObjC.unwrap($.NSBundle.mainBundle.resourcePath) + '/hotbar/engine.js';
  const src = $.NSString.stringWithContentsOfFileEncodingError(p, $.NSUTF8StringEncoding, null);
  if (src.isNil()) {
    const a = Application.currentApplication(); a.includeStandardAdditions = true;
    a.displayDialog("Part of the app is missing. Download Decrade's Hotbar Macro again.", { withTitle: "Decrade's Hotbar Macro", buttons: ['OK'] });
    return;
  }
  (0, eval)(ObjC.unwrap(src));
  return run(argv);
}
function idle() { return 30; }
