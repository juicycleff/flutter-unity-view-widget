//
//  UnityPlayerUtils.swift
//  flutter_unity_widget
//
//  Created by Rex Raphael on 30/01/2021.
//

import Foundation
import UnityFramework

private var unity_warmed_up = false
// Hack to work around iOS SDK 4.3 linker problem
// we need at least one __TEXT, __const section entry in main application .o files
// to get this section emitted at right time and so avoid LC_ENCRYPTION_INFO size miscalculation
private let constsection = 0

// keep arg for unity init from non main
var gArgc: Int32 = 0
var gArgv: UnsafeMutablePointer<UnsafeMutablePointer<Int8>?>? = nil
var appLaunchOpts: [UIApplication.LaunchOptionsKey: Any]? = [:]

/***********************************PLUGIN_ENTRY STARTS**************************************/
public func InitUnityIntegration(argc: Int32, argv: UnsafeMutablePointer<UnsafeMutablePointer<Int8>?>?) {
    gArgc = argc
    gArgv = argv
}

public func InitUnityIntegrationWithOptions(
    argc: Int32,
    argv: UnsafeMutablePointer<UnsafeMutablePointer<Int8>?>?,
    _ launchingOptions:  [UIApplication.LaunchOptionsKey: Any]?) {
    gArgc = argc
    gArgv = argv
    appLaunchOpts = launchingOptions
}
/***********************************PLUGIN_ENTRY END**************************************/

// Load unity framework for fisrt run
func UnityFrameworkLoad() -> UnityFramework? {
    var bundlePath: String? = nil
    bundlePath = Bundle.main.bundlePath
    bundlePath = (bundlePath ?? "") + "/Frameworks/UnityFramework.framework"

    let bundle = Bundle(path: bundlePath ?? "")
    if bundle?.isLoaded == false {
        bundle?.load()
    }

    return bundle?.principalClass?.getInstance()
}

/*********************************** GLOBAL FUNCS & VARS START**************************************/
public var globalControllers: Array<FLTUnityWidgetController> = [FLTUnityWidgetController]()

private var unityPlayerUtils: UnityPlayerUtils? = nil
func GetUnityPlayerUtils() -> UnityPlayerUtils {

    if unityPlayerUtils == nil {
        unityPlayerUtils = UnityPlayerUtils()
    }

    return unityPlayerUtils ?? UnityPlayerUtils()
}

/*********************************** GLOBAL FUNCS & VARS END****************************************/

var controller: UnityAppController?
var sharedApplication: UIApplication?

@objc protocol UnityEventListener: AnyObject {

    func onReceiveMessage(_ message: UnsafePointer<Int8>?)

}

@objc public class UnityPlayerUtils: UIResponder, UIApplicationDelegate, UnityFrameworkListener {
    var ufw: UnityFramework!
    private var _isUnityPaused = false
    private var _isUnityReady = false
    private var _isUnityLoaded = false
    private var _isCreating = false
    private var _isUnloading = false
    private var _isListeningToAppState = false
    // Counts unloads, so that a timer of an earlier one can be told apart.
    private var _unloadCount = 0
    // Unity can't be unloaded while it is starting.
    private var _unloadWhenCreated = false
    private var _createCallbacks: [(_ error: String?) -> Void] = []

    // How long to wait for `UnityReady`. Exports made with an older unitypackage never post it.
    private let unityReadyTimeout = DispatchTimeInterval.milliseconds(100)

    // How long a new widget waits for an unload that is still running.
    private let unloadTimeout = DispatchTimeInterval.seconds(10)

    private let _eventLock = NSLock()
    private var _events: [() -> Void] = []

    /// Returns an error message if Unity could not be started
    func initUnity() -> String? {
        if (self.unityIsInitiallized()) {
            self.ufw?.showUnityWindow()
            return nil
        }

        self.ufw = UnityFrameworkLoad()
        if self.ufw == nil {
            return "UnityFramework.framework could not be loaded. " +
                "Check that it is embedded in the Runner target."
        }

        self.ufw?.setDataBundleId("com.unity3d.framework")

        registerUnityListener()
        self.ufw?.runEmbedded(withArgc: gArgc, argv: gArgv, appLaunchOpts: appLaunchOpts)

        if self.ufw?.appController() != nil {
            controller = self.ufw?.appController()
            controller?.unityMessageHandler = self.unityMessageHandlers
            controller?.unitySceneLoadedHandler = self.unitySceneLoadedHandlers
            self.ufw?.appController()?.window?.windowLevel = UIWindow.Level(UIWindow.Level.normal.rawValue - 1)
        }
        _isUnityLoaded = true
        return nil
    }

    // check if unity is initiallized
    func unityIsInitiallized() -> Bool {
        if self.ufw != nil {
            return true
        }

        return false
    }

    /// Starts Unity if it is not running yet. `completed` is called on the main thread,
    /// exactly once, with an error message if Unity could not be started.
    func createPlayer(completed: @escaping (_ error: String?) -> Void) {
        _unloadWhenCreated = false
        if isUnityReady() {
            completed(nil)
            return
        }

        _createCallbacks.append(completed)
        if _isCreating {
            return
        }
        _isCreating = true

        if _isUnloading {
            // unityDidUnload starts Unity again, this is only for when it never comes.
            // Unity can't be used in that case, it would still unload later on.
            let unloadCount = _unloadCount
            DispatchQueue.main.asyncAfter(deadline: .now() + unloadTimeout) {
                if self._isUnloading && self._isCreating && self._unloadCount == unloadCount {
                    self.finishCreating(error: "The previous Unity player did not finish unloading.")
                }
            }
            return
        }

        DispatchQueue.main.async {
            self.startUnity()
        }
    }

    private func startUnity() {
        // Development builds return from runEmbedded before Unity has started. Using Unity before
        // that is not safe, so wait for the `UnityReady` notification that XCodePostBuild.cs adds.
        var unityStarted = false
        var initReturned = false
        var finished = false
        var observer: NSObjectProtocol?

        let finish: (_ error: String?) -> Void = { error in
            if finished {
                return
            }
            finished = true
            if let observer = observer {
                NotificationCenter.default.removeObserver(observer)
            }
            self.finishCreating(error: error)
        }

        observer = NotificationCenter.default.addObserver(
            forName: NSNotification.Name("UnityReady"), object: nil, queue: nil, using: { _ in
                unityStarted = true
                if initReturned {
                    finish(nil)
                }
            })

        let error = self.initUnity()
        initReturned = true

        if error != nil || unityStarted {
            finish(error)
        } else {
            DispatchQueue.main.asyncAfter(deadline: .now() + unityReadyTimeout) {
                finish(nil)
            }
        }
    }

    private func finishCreating(error: String?) {
        _isCreating = false
        if error == nil {
            unity_warmed_up = true
            _isUnityReady = true
            _isUnityLoaded = true
            _isUnityPaused = false
            listenAppState()
        }

        let callbacks = _createCallbacks
        _createCallbacks.removeAll()
        for callback in callbacks {
            callback(error)
        }

        if _unloadWhenCreated {
            _unloadWhenCreated = false
            unload()
        }
    }

    func registerUnityListener() {
        if self.unityIsInitiallized() {
            self.ufw?.register(self)
        }
    }

    func unregisterUnityListener() {
        if self.unityIsInitiallized() {
            self.ufw?.unregisterFrameworkListener(self)
        }
    }

    @objc
    public func unityDidUnload(_ notification: Notification!) {
        unregisterUnityListener()
        self.ufw = nil
        self._isUnityReady = false
        self._isUnityLoaded = false
        self._isUnityPaused = false

        runOnMainThread {
            for c in globalControllers {
                c.handleUnloaded()
            }
        }

        if _isUnloading {
            _isUnloading = false
            if _isCreating {
                DispatchQueue.main.async {
                    self.startUnity()
                }
            }
        }
    }

    @objc func handleAppStateDidChange(notification: Notification?) {
        if !self._isUnityReady {
            return
        }

        let unityAppController = self.ufw?.appController() as? UnityAppController
        let application = UIApplication.shared

        if notification?.name == UIApplication.willResignActiveNotification {
            unityAppController?.applicationWillResignActive(application)
        } else if notification?.name == UIApplication.didEnterBackgroundNotification {
            unityAppController?.applicationDidEnterBackground(application)
        } else if notification?.name == UIApplication.willEnterForegroundNotification {
            unityAppController?.applicationWillEnterForeground(application)
        } else if notification?.name == UIApplication.didBecomeActiveNotification {
            unityAppController?.applicationDidBecomeActive(application)
        } else if notification?.name == UIApplication.willTerminateNotification {
            unityAppController?.applicationWillTerminate(application)
        } else if notification?.name == UIApplication.didReceiveMemoryWarningNotification {
            // UnityAppController does not implement applicationDidReceiveMemoryWarning:,
            // so forwarding it unconditionally throws an "unrecognized selector"
            // NSException and aborts the app the first time iOS posts a memory
            // warning — which routinely happens while a memory-heavy Unity scene
            // is loading. Only forward when the controller actually responds.
            if unityAppController?.responds(
                to: #selector(UIApplicationDelegate.applicationDidReceiveMemoryWarning(_:))) == true {
                unityAppController?.applicationDidReceiveMemoryWarning(application)
            }
        }
    }


    // Listener for app lifecycle eventa
    func listenAppState() {
        // Unity can be created again after an unload, don't forward every event twice.
        if _isListeningToAppState {
            return
        }
        _isListeningToAppState = true

        for name in [
            UIApplication.didBecomeActiveNotification,
            UIApplication.didEnterBackgroundNotification,
            UIApplication.willTerminateNotification,
            UIApplication.willResignActiveNotification,
            UIApplication.willEnterForegroundNotification,
            UIApplication.didReceiveMemoryWarningNotification
        ] {
            NotificationCenter.default.addObserver(
                self,
                selector: #selector(self.handleAppStateDidChange),
                name: name,
                object: nil)
        }
    }
    // Pause unity player
    func pause() {
        if !isUnityReady() {
            return
        }
        self.ufw?.pause(true)
        self._isUnityPaused = true
    }

    // Resume unity player
    func resume() {
        if !isUnityReady() {
            return
        }
        self.ufw?.pause(false)
        self._isUnityPaused = false
    }

    // Unoad unity player
    func unload() {
        if _isCreating {
            _unloadWhenCreated = true
            return
        }
        if !isUnityReady() {
            return
        }

        resume()
        // unityDidUnload may be called before or after unloadApplication returns.
        _unloadCount += 1
        _isUnloading = true
        self.ufw?.unloadApplication()
    }

    func isUnityReady() -> Bool {
        return unityIsInitiallized() && _isUnityReady && !_isUnloading
    }

    func isUnityLoaded() -> Bool {
        return _isUnityLoaded && !_isUnloading
    }

    /// Also true when Unity is still starting, and will be unloaded after that.
    func isUnityUnloading() -> Bool {
        return _isUnloading || _unloadWhenCreated
    }

    func isUnityPaused() -> Bool {
        return _isUnityPaused
    }

    // Quit unity player application
    func quit() {
        self.ufw?.quitApplication(0)
        self._isUnityLoaded = false
    }

    // Post message to unity
    func postMessageToUnity(gameObject: String?, unityMethodName: String?, unityMessage: String?) {
        if self.unityIsInitiallized() && !_isUnloading {
            self.ufw?.sendMessageToGO(withName: gameObject, functionName: unityMethodName, message: unityMessage)
        }
    }

    /// Unity scripts can call us from any thread, Flutter channels only work on the main thread.
    /// The blocks run in the order of these calls, also when they come from different threads.
    private func runOnMainThread(_ block: @escaping () -> Void) {
        _eventLock.lock()
        _events.append(block)
        _eventLock.unlock()

        if Thread.isMainThread {
            runEvents()
        } else {
            DispatchQueue.main.async(execute: runEvents)
        }
    }

    private func runEvents() {
        while true {
            _eventLock.lock()
            let event = _events.isEmpty ? nil : _events.removeFirst()
            _eventLock.unlock()

            guard let event = event else {
                return
            }
            event()
        }
    }

    /// Handle incoming unity messages looping through all controllers and passing payload to
    /// the controller handler methods
    @objc
    func unityMessageHandlers(_ message: UnsafePointer<Int8>?) {
        // Copy the text now, the pointer is only valid during this call.
        let text = message.map { String(cString: $0) } ?? ""
        runOnMainThread {
            for c in globalControllers {
                c.handleMessage(message: text)
            }
        }
    }

    /// The generated Xcode code declares the last 3 parameters as pointers, but Unity passes plain values.
    /// A scene with build index 0 therefore arrives as nil, and only the low bits of each value are defined.
    func unitySceneLoadedHandlers(name: UnsafePointer<Int8>?, buildIndex: UnsafePointer<Int32>?, isLoaded: UnsafePointer<Bool>?, isValid: UnsafePointer<Bool>?) {
        let info: Dictionary<String, Any> = [
            "name": name.map { String(cString: $0) } ?? "",
            "buildIndex": Int(Int32(truncatingIfNeeded: Int(bitPattern: buildIndex))),
            "isLoaded": UInt8(truncatingIfNeeded: Int(bitPattern: isLoaded)) != 0,
            "isValid": UInt8(truncatingIfNeeded: Int(bitPattern: isValid)) != 0,
        ]

        runOnMainThread {
            for c in globalControllers {
                c.handleSceneChangeEvent(info: info)
            }
        }
    }
}
