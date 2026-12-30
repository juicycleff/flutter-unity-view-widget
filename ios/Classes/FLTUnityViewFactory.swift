//
//  FLTUnityViewFactory.swift
//  flutter_unity_widget
//
//  Created by Rex Raphael on 30/01/2021.
//

import Foundation

class FLTUnityWidgetFactory: NSObject, FlutterPlatformViewFactory {
    private weak var registrar: FlutterPluginRegistrar?

    init(registrar: NSObjectProtocol & FlutterPluginRegistrar) {
        super.init()
        self.registrar = registrar
    }

    func createArgsCodec() -> (NSObjectProtocol & FlutterMessageCodec) {
        return FlutterStandardMessageCodec.sharedInstance()
    }
    
    func create(withFrame frame: CGRect, viewIdentifier viewId: Int64, arguments args: Any?) -> FlutterPlatformView {
        let controller = FLTUnityWidgetController(
            frame: frame,
            viewIdentifier: viewId,
            arguments: args,
            registrar: registrar!)
        return FLTUnityPlatformView(controller: controller)
    }
}

/// Flutter only lets go of a platform view when its widget is gone. Dart can't tell us about
/// a widget that is removed before its view was ready, so clean up here too.
class FLTUnityPlatformView: NSObject, FlutterPlatformView {
    private let controller: FLTUnityWidgetController

    init(controller: FLTUnityWidgetController) {
        self.controller = controller
        super.init()
    }

    func view() -> UIView {
        return controller.view()
    }

    deinit {
        let controller = self.controller
        if Thread.isMainThread {
            controller.dispose()
        } else {
            DispatchQueue.main.async {
                controller.dispose()
            }
        }
    }
}
