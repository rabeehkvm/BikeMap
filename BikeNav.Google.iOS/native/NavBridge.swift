import CoreLocation
import Foundation
import GoogleMaps
import GoogleNavigation
import UIKit

/// The only class .NET sees. Call everything from the main thread.
@objc(NavBridge)
public final class NavBridge: NSObject, GMSNavigatorListener {
  private static let shared = NavBridge()
  private var session: GMSNavigationSession?
  private var mapView: GMSMapView?
  private var onUpdate: ((NSString) -> Void)?
  private var keyGiven = false
  private var run = 0

  @objc(startWithKey:company:latitude:longitude:onStarted:onUpdate:onError:)
  public static func start(
    key: String, company: String, latitude: Double, longitude: Double,
    onStarted: @escaping () -> Void, onUpdate: @escaping (NSString) -> Void, onError: @escaping (NSString) -> Void
  ) {
    let me = shared
    me.run += 1
    let run = me.run
    // The customer's own key. Must run before any other SDK call, once per app launch.
    if !me.keyGiven {
      guard GMSServices.provideAPIKey(key) else { return onError("Google did not accept this key.") }
      me.keyGiven = true
    }
    GMSNavigationServices.showTermsAndConditionsDialogIfNeeded(withTitle: "Google navigation", companyName: company) { accepted in
      guard run == me.run else { return }
      guard accepted else { return onError("Google terms were not accepted.") }
      guard let session = GMSNavigationServices.createNavigationSession(), let navigator = session.navigator else {
        return onError("Google navigation could not start. Check the key.")
      }
      me.session = session
      me.onUpdate = onUpdate
      session.isStarted = true
      session.travelMode = .twoWheeler
      session.roadSnappedLocationProvider?.allowsBackgroundLocationUpdates = true
      navigator.add(me)
      guard let to = GMSNavigationWaypoint(
        location: CLLocationCoordinate2D(latitude: latitude, longitude: longitude), title: "Destination")
      else { return onError("That destination cannot be used.") }
      navigator.setDestinations([to]) { status in
        guard run == me.run else { return }
        switch status {
        case .OK:
          navigator.isGuidanceActive = true
          onStarted()
        case .apiKeyNotAuthorized:
          onError("Google did not accept this key. Check that Navigation SDK and billing are on, then wait 5 minutes.")
        case .quotaExceeded: onError("Your Google limit is used up.")
        case .networkError: onError("No internet connection.")
        default: onError("Google found no route.")
        }
      }
    }
  }

  @objc public static func createMapView() -> UIView {
    let view = GMSMapView(options: GMSMapViewOptions())
    if let session = shared.session { _ = view.enableNavigation(with: session) }
    view.followingPerspective = .tilted
    view.cameraMode = .following
    shared.mapView = view
    return view
  }

  @objc public static func stop() {
    shared.run += 1
    shared.onUpdate = nil
    shared.mapView = nil
    if let navigator = shared.session?.navigator {
      navigator.isGuidanceActive = false
      navigator.clearDestinations()
      navigator.remove(shared)
    }
    shared.session?.isStarted = false
    shared.session = nil
  }

  public func navigator(_ navigator: GMSNavigator, didUpdate navInfo: GMSNavigationNavInfo) {
    guard navInfo.navState == .enroute, let step = navInfo.currentStep else { return }
    send(
      turn: Self.turnName(step.maneuver), metres: navInfo.distanceToCurrentStepMeters,
      road: step.simpleRoadName ?? step.fullRoadName ?? "", remaining: navInfo.distanceToFinalDestinationMeters,
      seconds: navInfo.timeToFinalDestinationSeconds,
      exit: step.roundaboutTurnNumber > 0 ? Int(step.roundaboutTurnNumber) : nil)
  }

  public func navigator(_ navigator: GMSNavigator, didArriveAt waypoint: GMSNavigationWaypoint) {
    send(turn: "arrive", metres: 0, road: "Destination", remaining: 0, seconds: 0, exit: nil)
  }

  private func send(turn: String, metres: Double, road: String, remaining: Double, seconds: Double, exit: Int?) {
    func whole(_ v: Double) -> Int { v.isFinite ? Int(v.rounded()) : 0 }
    var o: [String: Any] = [
      "turn": turn, "metres": whole(metres), "road": road, "remaining": whole(remaining), "seconds": whole(seconds),
    ]
    if let exit { o["exit"] = exit }
    if let data = try? JSONSerialization.data(withJSONObject: o), let text = String(data: data, encoding: .utf8) {
      onUpdate?(text as NSString)
    }
  }

  private static func turnName(_ m: GMSNavigationManeuver) -> String {
    switch m {
    case .destination, .destinationLeft, .destinationRight: return "arrive"
    case .turnLeft, .onRampLeft, .offRampLeft: return "left"
    case .turnRight, .onRampRight, .offRampRight: return "right"
    case .turnSharpLeft, .onRampSharpLeft, .offRampSharpLeft: return "sharp-left"
    case .turnSharpRight, .onRampSharpRight, .offRampSharpRight: return "sharp-right"
    case .turnSlightLeft, .turnKeepLeft, .forkLeft, .mergeLeft, .onRampSlightLeft, .onRampKeepLeft,
      .offRampSlightLeft, .offRampKeepLeft:
      return "slight-left"
    case .turnSlightRight, .turnKeepRight, .forkRight, .mergeRight, .onRampSlightRight, .onRampKeepRight,
      .offRampSlightRight, .offRampKeepRight:
      return "slight-right"
    case .turnUTurnClockwise, .turnUTurnCounterClockwise, .onRampUTurnClockwise, .onRampUTurnCounterClockwise,
      .offRampUTurnClockwise, .offRampUTurnCounterClockwise:
      return "uturn"
    case .roundaboutClockwise, .roundaboutCounterClockwise, .roundaboutLeftClockwise, .roundaboutLeftCounterClockwise,
      .roundaboutRightClockwise, .roundaboutRightCounterClockwise, .roundaboutSharpLeftClockwise,
      .roundaboutSharpLeftCounterClockwise, .roundaboutSharpRightClockwise, .roundaboutSharpRightCounterClockwise,
      .roundaboutSlightLeftClockwise, .roundaboutSlightLeftCounterClockwise, .roundaboutSlightRightClockwise,
      .roundaboutSlightRightCounterClockwise, .roundaboutStraightClockwise, .roundaboutStraightCounterClockwise,
      .roundaboutUTurnClockwise, .roundaboutUTurnCounterClockwise:
      return "roundabout"
    default: return "straight"
    }
  }
}
