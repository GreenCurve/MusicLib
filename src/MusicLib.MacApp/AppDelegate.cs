using AppKit;
using Foundation;
using ObjCRuntime;

namespace MusicLib.MacApp;

[Register("AppDelegate")]
public sealed class AppDelegate : NSApplicationDelegate
{
    private MainWindowController? _mainWindow;

    public override void DidFinishLaunching(NSNotification notification)
    {
        BuildMainMenu();

        _mainWindow = new MainWindowController();
        _mainWindow.ShowWindow(this);
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
    }

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => true;

    public override void WillTerminate(NSNotification notification)
    {
        _mainWindow?.Shutdown();
    }

    // Standard macOS menu bar so Cmd+Q, Cmd+W, and Cmd+C/V/X/A work in text fields.
    private static void BuildMainMenu()
    {
        var mainMenu = new NSMenu();

        var appMenuItem = new NSMenuItem();
        mainMenu.AddItem(appMenuItem);
        var appMenu = new NSMenu();
        appMenu.AddItem(new NSMenuItem("Quit MusicLib", new Selector("terminate:"), "q"));
        appMenuItem.Submenu = appMenu;

        var editMenuItem = new NSMenuItem();
        mainMenu.AddItem(editMenuItem);
        var editMenu = new NSMenu("Edit");
        editMenu.AddItem(new NSMenuItem("Undo", new Selector("undo:"), "z"));
        editMenu.AddItem(new NSMenuItem("Redo", new Selector("redo:"), "Z"));
        editMenu.AddItem(NSMenuItem.SeparatorItem);
        editMenu.AddItem(new NSMenuItem("Cut", new Selector("cut:"), "x"));
        editMenu.AddItem(new NSMenuItem("Copy", new Selector("copy:"), "c"));
        editMenu.AddItem(new NSMenuItem("Paste", new Selector("paste:"), "v"));
        editMenu.AddItem(new NSMenuItem("Select All", new Selector("selectAll:"), "a"));
        editMenuItem.Submenu = editMenu;

        var windowMenuItem = new NSMenuItem();
        mainMenu.AddItem(windowMenuItem);
        var windowMenu = new NSMenu("Window");
        windowMenu.AddItem(new NSMenuItem("Close", new Selector("performClose:"), "w"));
        windowMenu.AddItem(new NSMenuItem("Minimize", new Selector("performMiniaturize:"), "m"));
        windowMenuItem.Submenu = windowMenu;

        NSApplication.SharedApplication.MainMenu = mainMenu;
    }
}
