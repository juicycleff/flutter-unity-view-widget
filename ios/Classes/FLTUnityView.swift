//
//  FLTUnityView.swift
//  flutter_unity_widget
//
//  Created by Rex Raphael on 30/01/2021.
//

import Foundation
import UIKit
import UnityFramework

class FLTUnityView: UIView {
    override func layoutSubviews() {
        super.layoutSubviews()
        // With more than one widget only the one that holds the Unity view may resize it.
        let unityView = GetUnityPlayerUtils().ufw?.appController()?.rootView
        if (!self.bounds.isEmpty && unityView?.superview == self) {
            unityView?.frame = self.bounds
        }
    }
}
