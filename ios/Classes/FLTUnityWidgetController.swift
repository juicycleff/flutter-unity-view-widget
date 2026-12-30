//
//  FLTUnityViewController.swift
//  flutter_unity_widget
//
//  Created by Rex Raphael on 30/01/2021.
//

import Foundation
import UnityFramework

// Defines unity controllable from Flutter.
public class FLTUnityWidgetController: NSObject, FLTUnityOptionsSink, FlutterPlatformView {
    /// Events held back for a Dart side that is not listening yet. When full, the oldest is dropped.
    private static let maxPendingEvents = 500

    private var _rootView: FLTUnityView
    private var viewId: Int64 = 0
    private var channel: FlutterMethodChannel?
    private weak var registrar: (NSObjectProtocol & FlutterPluginRegistrar)?

    private var _disposed = false
    private let _unloadOnDispose: Bool

    // Unity can send messages before Dart has a handler on the channel, and those would be lost.
    // They are queued until Dart calls `unity#waitForUnity`.
    private var _dartIsListening = false
    private var _pendingEvents: [(name: String, arguments: Any?)] = []

    // The reply to `unity#waitForUnity`, held until Unity has started or failed to start.
    private var _creationFinished = false
    private var _waitForUnityResults: [FlutterResult] = []

    init(
        frame: CGRect,
        viewIdentifier viewId: Int64,
        arguments args: Any?,
        registrar: NSObjectProtocol & FlutterPluginRegistrar
    ) {
        self._rootView = FLTUnityView(frame: frame)
        self._unloadOnDispose = (args as? [String: Any])?["unloadOnDispose"] as? Bool ?? false
        super.init()

        globalControllers.append(self)

        self.viewId = viewId

        let channelName = String(format: "plugin.xraph.com/unity_view_%lld", viewId)
        self.channel = FlutterMethodChannel(name: channelName, binaryMessenger: registrar.messenger())

        self.channel?.setMethodCallHandler(self.methodHandler)
        self.attachView()
    }

    func methodHandler(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
        switch call.method {
        case "unity#dispose":
            self.dispose()
            result(nil)
        case "unity#waitForUnity":
            self.waitForUnity(result: result)

        // State queries. These must not reattach, resume or start Unity.
        case "unity#isReady":
            result(GetUnityPlayerUtils().isUnityReady())
        case "unity#isLoaded":
            result(GetUnityPlayerUtils().isUnityLoaded())
        case "unity#isPaused":
            result(GetUnityPlayerUtils().isUnityPaused())
        case "unity#inBackground":
            result(UIApplication.shared.applicationState == .background)

        // Dart calls this `unity#createPlayer`, the second name is kept for older callers.
        case "unity#createPlayer", "unity#createUnityPlayer":
            self.attachView { error in
                // Unity can be unloaded again while it is starting.
                result(error == nil && !GetUnityPlayerUtils().isUnityUnloading())
            }
        case "unity#pausePlayer":
            self.reattachView()
            GetUnityPlayerUtils().pause()
            result(nil)
        case "unity#resumePlayer":
            if GetUnityPlayerUtils().isUnityReady() {
                self.reattachView()
                GetUnityPlayerUtils().resume()
            } else {
                // Unity was unloaded, or is about to be. Starting it again also resumes it.
                self.attachView()
            }
            result(nil)
        case "unity#postMessage":
            self.reattachView()
            self.postMessage(call: call, result: result)
        case "unity#postMessages":
            self.reattachView()
            self.postMessages(call: call, result: result)
        case "unity#unloadPlayer":
            GetUnityPlayerUtils().unload()
            result(nil)
        case "unity#quitPlayer":
            GetUnityPlayerUtils().quit()
            result(nil)
        default:
            result(FlutterMethodNotImplemented)
        }
    }

    func setDisabledUnload(enabled: Bool) {

    }

    public func view() -> UIView {
        return _rootView;
    }

    /// Starts Unity if needed and moves its view into this widget.
    func attachView(completed: ((_ error: String?) -> Void)? = nil) {
        GetUnityPlayerUtils().createPlayer(completed: { [weak self] error in
            if let self = self, !self._disposed {
                if let error = error {
                    self.handleError(code: "UNITY_CREATE_FAILED", message: error)
                } else {
                    self.addUnityView()
                    GetUnityPlayerUtils().resume()
                }
                self.finishCreation()
            }
            completed?(error)
        })
    }

    private func addUnityView() {
        guard let unityView = GetUnityPlayerUtils().ufw?.appController()?.rootView else {
            return
        }

        if let superview = unityView.superview {
            unityView.removeFromSuperview()
            superview.layoutIfNeeded()
        }

        _rootView.addSubview(unityView)
        _rootView.setNeedsLayout()
        _rootView.layoutIfNeeded()
        self.sendEvent("events#onViewReattached", arguments: "")
    }

    /// Takes the Unity view back if another widget has it. Never starts Unity,
    /// and leaves a paused player paused.
    func reattachView() {
        guard GetUnityPlayerUtils().isUnityReady(),
              let unityView = GetUnityPlayerUtils().ufw?.appController()?.rootView else {
            return
        }

        if unityView.superview != _rootView {
            addUnityView()
        }
    }

    func removeViewIfNeeded() {
        if GetUnityPlayerUtils().ufw == nil {
            return
        }

        let unityView = GetUnityPlayerUtils().ufw?.appController()?.rootView
        if _rootView == unityView?.superview {
            if globalControllers.isEmpty {
                unityView?.removeFromSuperview()
            } else {
                globalControllers.last?.reattachView()
            }
        }
    }

    func dispose() {
        if _disposed {
            return
        }

        globalControllers.removeAll{ value in
            return value == self
        }

        channel?.setMethodCallHandler(nil)
        removeViewIfNeeded()

        _disposed = true
        _pendingEvents.removeAll()
        finishCreation()

        // Other widgets share the same player, so only the last one may unload it.
        if _unloadOnDispose && globalControllers.isEmpty {
            GetUnityPlayerUtils().unload()
        }
    }

    // MARK: - Events to Flutter

    private func waitForUnity(result: @escaping FlutterResult) {
        _waitForUnityResults.append(result)
        if _creationFinished {
            finishCreation()
        }
    }

    private func finishCreation() {
        _creationFinished = true
        if _waitForUnityResults.isEmpty {
            return
        }

        let results = _waitForUnityResults
        _waitForUnityResults.removeAll()
        for result in results {
            result(nil)
        }

        // Dart sets its handler before calling `unity#waitForUnity`, so events can flow from here.
        _dartIsListening = true
        let events = _pendingEvents
        _pendingEvents.removeAll()
        for event in events {
            channel?.invokeMethod(event.name, arguments: event.arguments)
        }
    }

    /// Must be called on the main thread.
    private func sendEvent(_ name: String, arguments: Any?) {
        if _disposed {
            return
        }

        if _dartIsListening {
            channel?.invokeMethod(name, arguments: arguments)
            return
        }

        if _pendingEvents.count >= FLTUnityWidgetController.maxPendingEvents {
            NSLog("flutter_unity_widget: too many events before Flutter was ready, dropping the oldest")
            _pendingEvents.removeFirst()
        }
        _pendingEvents.append((name: name, arguments: arguments))
    }

    /// Handles messages from unity in the current view
    func handleMessage(message: String) {
        self.sendEvent("events#onUnityMessage", arguments: message)
    }

    /// Handles scene changed event from unity in the current view
    func handleSceneChangeEvent(info: Dictionary<String, Any>) {
        self.sendEvent("events#onUnitySceneLoaded", arguments: info)
    }

    /// Handles unity being unloaded
    func handleUnloaded() {
        // A widget that waits for Unity to start again has nothing to do with this unload.
        if !_creationFinished {
            return
        }
        self.sendEvent("events#onUnityUnloaded", arguments: true)
    }

    /// Reports a failure to the widget's `onUnityError`
    func handleError(code: String, message: String) {
        NSLog("flutter_unity_widget: \(code) \(message)")
        self.sendEvent("events#onUnityError", arguments: ["code": code, "message": message])
    }

    // MARK: - Messages to Unity

    private func postMessage(arguments: Any?) -> Bool {
        guard let args = arguments as? [String: Any],
              let gObj = args["gameObject"] as? String,
              let method = args["methodName"] as? String,
              let message = args["message"] as? String else {
            return false
        }

        GetUnityPlayerUtils().postMessageToUnity(gameObject: gObj, unityMethodName: method, unityMessage: message)
        return true
    }

    /// Post messages to unity from flutter
    func postMessage(call: FlutterMethodCall, result: FlutterResult) {
        if postMessage(arguments: call.arguments) {
            result(nil)
        } else {
            result(FlutterError(code: "-1", message: "iOS could not extract " +
                   "flutter arguments in method: (postMessage)", details: nil))
        }
    }

    /// Post a list of messages to unity, in order, from a single flutter call
    func postMessages(call: FlutterMethodCall, result: FlutterResult) {
        guard let messages = call.arguments as? [Any] else {
            result(FlutterError(code: "-1", message: "iOS could not extract " +
                   "flutter arguments in method: (postMessages)", details: nil))
            return
        }

        var invalid = 0
        for message in messages where !postMessage(arguments: message) {
            invalid += 1
        }

        if invalid == 0 {
            result(nil)
        } else {
            result(FlutterError(code: "-1", message: "iOS could not extract \(invalid) of " +
                   "\(messages.count) messages in method: (postMessages)", details: nil))
        }
    }
}
