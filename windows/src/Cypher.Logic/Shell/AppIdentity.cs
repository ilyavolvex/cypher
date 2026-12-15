namespace Cypher.Logic.Shell;

/// <summary>Names Windows uses to tell this app apart.</summary>
public static class AppIdentity
{
    /// <summary>
    /// AppUserModelID: groups the taskbar buttons and any notification under one app. Microsoft's
    /// form is Company.Product, at most 128 characters, no spaces. It must be the same in two
    /// places: the process (SetCurrentProcessExplicitAppUserModelID before the first window) and
    /// the Start menu shortcut's System.AppUserModel.ID property. Velopack writes the shortcut and
    /// sets that property only when packed with <c>vpk pack --aumid</c>; without it the shortcut
    /// gets none while VelopackApp.Run() sets "velopack.{packId}" on the process, so they would
    /// not match. Pack with <c>--aumid VolvexAI.Cypher</c>.
    /// </summary>
    public const string AppUserModelId = "VolvexAI.Cypher";

    /// <summary>
    /// Single instance names, one pair per user: the object lives in the session namespace (the
    /// default for a named object made in a user session, "Local\", per Microsoft's "Kernel object
    /// namespaces"), so two people signed in with fast user switching never meet. The SID is in the
    /// name as well because two users can share one session (Run as different user), and a name
    /// the other user made first could not be opened.
    /// </summary>
    public static string InstanceMutexName(string userSid) => "Cypher-" + userSid;

    /// <summary>The event a second launch sets to tell the first to open a window.</summary>
    public static string InstanceSignalName(string userSid) => "Cypher-" + userSid + "-open";
}
