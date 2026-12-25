package com.bikenav.google

import android.app.Activity
import android.app.Service
import android.content.Intent
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.Message
import android.os.Messenger
import android.view.View
import com.google.android.gms.maps.GoogleMap
import com.google.android.libraries.mapsplatform.turnbyturn.TurnByTurnManager
import com.google.android.libraries.mapsplatform.turnbyturn.model.Maneuver
import com.google.android.libraries.mapsplatform.turnbyturn.model.NavInfo
import com.google.android.libraries.mapsplatform.turnbyturn.model.NavState
import com.google.android.libraries.navigation.NavigationApi
import com.google.android.libraries.navigation.NavigationUpdatesOptions
import com.google.android.libraries.navigation.NavigationView
import com.google.android.libraries.navigation.Navigator
import com.google.android.libraries.navigation.RoutingOptions
import com.google.android.libraries.navigation.Waypoint
import org.json.JSONObject

interface NavCallback {
    fun onStarted()
    fun onUpdate(json: String)
    fun onError(message: String)
}

/** The only class .NET sees. Call everything from the main thread. */
class NavBridge private constructor() {
    companion object {
        private var navigator: Navigator? = null
        private var view: NavigationView? = null
        private var callback: NavCallback? = null
        private val arrival = Navigator.ArrivalListener { send("arrive", 0, "Destination", 0, 0, null) }

        @JvmStatic
        fun start(activity: Activity, key: String, company: String, lat: Double, lng: Double, cb: NavCallback) {
            callback = cb
            // The customer's own key. Must run before any other SDK call.
            NavigationApi.setApiKey(key)
            if (NavigationApi.areTermsAccepted(activity.application)) {
                openNavigator(activity, lat, lng, cb)
                return
            }
            NavigationApi.showTermsAndConditionsDialog(activity, company) { accepted ->
                if (accepted) {
                    openNavigator(activity, lat, lng, cb)
                } else {
                    cb.onError("Google terms were not accepted.")
                }
            }
        }

        private fun openNavigator(activity: Activity, lat: Double, lng: Double, cb: NavCallback) {
            NavigationApi.getNavigator(activity.application, object : NavigationApi.NavigatorListener {
                override fun onNavigatorReady(nav: Navigator) {
                    if (callback !== cb) return // stopped while loading
                    navigator = nav
                    nav.setTaskRemovedBehavior(Navigator.TaskRemovedBehavior.QUIT_SERVICE)
                    nav.addArrivalListener(arrival)
                    nav.registerServiceForNavUpdates(
                        activity.packageName, NavInfoService::class.java.name,
                        NavigationUpdatesOptions.builder()
                            .setNumNextStepsToPreview(1)
                            .setGeneratedStepImagesType(NavigationUpdatesOptions.GeneratedStepImagesType.NONE)
                            .setDisplayMetrics(activity.resources.displayMetrics) // required even without images
                            .build(),
                    )
                    val to = Waypoint.builder().setLatLng(lat, lng).setTitle("Destination").build()
                    val options = RoutingOptions().travelMode(RoutingOptions.TravelMode.TWO_WHEELER)
                    nav.setDestinations(listOf(to), options).setOnResultListener { status ->
                        if (callback !== cb) return@setOnResultListener
                        if (status == Navigator.RouteStatus.OK) {
                            nav.startGuidance()
                            cb.onStarted()
                        } else cb.onError(
                            when (status) {
                                Navigator.RouteStatus.QUOTA_CHECK_FAILED -> "Your Google limit is used up, or the key or billing is not ready."
                                Navigator.RouteStatus.NETWORK_ERROR -> "No internet connection."
                                else -> "Google found no route ($status)."
                            },
                        )
                    }
                }

                override fun onError(@NavigationApi.ErrorCode code: Int) {
                    if (callback !== cb) return
                    cb.onError(
                        when (code) {
                            NavigationApi.ErrorCode.NOT_AUTHORIZED -> "Google did not accept this key. Check that Navigation SDK and billing are on, then wait 5 minutes."
                            NavigationApi.ErrorCode.TERMS_NOT_ACCEPTED -> "Google terms were not accepted."
                            NavigationApi.ErrorCode.NETWORK_ERROR -> "No internet connection."
                            NavigationApi.ErrorCode.LOCATION_PERMISSION_MISSING -> "Location permission is needed."
                            else -> "Google navigation error $code."
                        },
                    )
                }
            })
        }

        @JvmStatic
        fun createMapView(activity: Activity): View {
            val v = NavigationView(activity)
            view = v
            v.onCreate(null)
            v.onStart()
            v.onResume()
            v.getMapAsync { map -> map.followMyLocation(GoogleMap.CameraPerspective.TILTED) }
            return v
        }

        @JvmStatic
        fun stop() {
            callback = null
            view?.run { onPause(); onStop(); onDestroy() }
            view = null
            navigator?.run {
                stopGuidance()
                clearDestinations()
                removeArrivalListener(arrival)
                unregisterServiceForNavUpdates()
            }
            navigator = null
        }

        internal fun onNavInfo(info: NavInfo) {
            val step = info.currentStep ?: return
            if (info.navState != NavState.ENROUTE) return
            send(
                turnName(step.maneuver), info.distanceToCurrentStepMeters ?: 0, step.simpleRoadName ?: step.fullRoadName ?: "",
                info.distanceToFinalDestinationMeters ?: 0, info.timeToFinalDestinationSeconds ?: 0, step.roundaboutTurnNumber,
            )
        }

        private fun send(turn: String, metres: Int, road: String, remaining: Int, seconds: Int, exit: Int?) {
            callback?.onUpdate(
                JSONObject().put("turn", turn).put("metres", metres).put("road", road)
                    .put("remaining", remaining).put("seconds", seconds).put("exit", exit ?: JSONObject.NULL).toString(),
            )
        }

        private fun turnName(m: Int): String = when (m) {
            Maneuver.DESTINATION, Maneuver.DESTINATION_LEFT, Maneuver.DESTINATION_RIGHT -> "arrive"
            Maneuver.TURN_LEFT, Maneuver.ON_RAMP_LEFT, Maneuver.OFF_RAMP_LEFT -> "left"
            Maneuver.TURN_RIGHT, Maneuver.ON_RAMP_RIGHT, Maneuver.OFF_RAMP_RIGHT -> "right"
            Maneuver.TURN_SHARP_LEFT, Maneuver.ON_RAMP_SHARP_LEFT, Maneuver.OFF_RAMP_SHARP_LEFT -> "sharp-left"
            Maneuver.TURN_SHARP_RIGHT, Maneuver.ON_RAMP_SHARP_RIGHT, Maneuver.OFF_RAMP_SHARP_RIGHT -> "sharp-right"
            Maneuver.TURN_SLIGHT_LEFT, Maneuver.TURN_KEEP_LEFT, Maneuver.FORK_LEFT, Maneuver.MERGE_LEFT,
            Maneuver.ON_RAMP_SLIGHT_LEFT, Maneuver.ON_RAMP_KEEP_LEFT, Maneuver.OFF_RAMP_SLIGHT_LEFT, Maneuver.OFF_RAMP_KEEP_LEFT -> "slight-left"
            Maneuver.TURN_SLIGHT_RIGHT, Maneuver.TURN_KEEP_RIGHT, Maneuver.FORK_RIGHT, Maneuver.MERGE_RIGHT,
            Maneuver.ON_RAMP_SLIGHT_RIGHT, Maneuver.ON_RAMP_KEEP_RIGHT, Maneuver.OFF_RAMP_SLIGHT_RIGHT, Maneuver.OFF_RAMP_KEEP_RIGHT -> "slight-right"
            Maneuver.TURN_U_TURN_CLOCKWISE, Maneuver.TURN_U_TURN_COUNTERCLOCKWISE, Maneuver.ON_RAMP_U_TURN_CLOCKWISE,
            Maneuver.ON_RAMP_U_TURN_COUNTERCLOCKWISE, Maneuver.OFF_RAMP_U_TURN_CLOCKWISE, Maneuver.OFF_RAMP_U_TURN_COUNTERCLOCKWISE -> "uturn"
            Maneuver.ROUNDABOUT_CLOCKWISE, Maneuver.ROUNDABOUT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_LEFT_CLOCKWISE, Maneuver.ROUNDABOUT_LEFT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_RIGHT_CLOCKWISE, Maneuver.ROUNDABOUT_RIGHT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_SHARP_LEFT_CLOCKWISE, Maneuver.ROUNDABOUT_SHARP_LEFT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_SHARP_RIGHT_CLOCKWISE, Maneuver.ROUNDABOUT_SHARP_RIGHT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_SLIGHT_LEFT_CLOCKWISE, Maneuver.ROUNDABOUT_SLIGHT_LEFT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_SLIGHT_RIGHT_CLOCKWISE, Maneuver.ROUNDABOUT_SLIGHT_RIGHT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_STRAIGHT_CLOCKWISE, Maneuver.ROUNDABOUT_STRAIGHT_COUNTERCLOCKWISE,
            Maneuver.ROUNDABOUT_U_TURN_CLOCKWISE, Maneuver.ROUNDABOUT_U_TURN_COUNTERCLOCKWISE -> "roundabout"
            else -> "straight"
        }
    }
}

/** Receives Google's turn-by-turn feed, about once a second. */
class NavInfoService : Service() {
    private val manager = TurnByTurnManager.createInstance()
    private val messenger = Messenger(object : Handler(Looper.getMainLooper()) {
        override fun handleMessage(msg: Message) {
            if (msg.what == TurnByTurnManager.MSG_NAV_INFO) manager.readNavInfoFromBundle(msg.data)?.let(NavBridge::onNavInfo)
        }
    })

    override fun onBind(intent: Intent): IBinder = messenger.binder
}
