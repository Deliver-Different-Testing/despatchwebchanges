/**
 * DispatchMap Component
 *
 * Main React component for the dispatch map.
 * Displays job markers and courier positions on HERE Maps.
 */

import React, {useCallback, useEffect, useEffectEvent, useRef, useState} from 'react';
import {createPortal} from 'react-dom';
import {useQuery} from '@tanstack/react-query';
import {Box, Progress, Text} from '@mantine/core';
import type {DispatchMapProps} from './DispatchMap.types';
import {COURIER_REFRESH_INTERVAL_MS} from './DispatchMap.types';
import {useHereMap} from './useHereMap';
import {useMapPreferences} from './useMapPreferences';
import {getDefaultMapCenter} from '../here-map/HereMap.types';
import {JobMarkerManager} from './JobMarkerManager';
import {DispatchCourierMarkerManager} from './DispatchCourierMarkerManager';
import {MapControlButtons} from './MapControlButtons';
import {MapZoomViewControls} from './MapZoomViewControls';
import {getAvailableCourierLocations, getClearListEnvelope} from '../../../api/courierApi';
import {queryKeys} from '../../../api/queryClient';
import styles from './DispatchMap.module.css';


export function DispatchMap({
    jobs,
    currentJob,
    mapCenter,
    mapZoom,
    onMarkerClick,
    showAvailableCouriers = false,
    clearListId,
    onEnvelopeUpdate,
    preferenceScope,
    courierFlagLastDelivery,
}: DispatchMapProps) {
    // Refs for managers
    const jobMarkerManagerRef = useRef<JobMarkerManager | null>(null);
    const courierMarkerManagerRef = useRef<DispatchCourierMarkerManager | null>(null);
    const uiRef = useRef<H.ui.UI | null>(null);
    const mapInstanceRef = useRef<H.Map | null>(null);
    const [defaultLayers, setDefaultLayers] = useState<H.service.DefaultLayers | null>(null);
    const [platformInstance, setPlatformInstance] = useState<H.service.Platform | null>(null);

    // Map preferences (auto zoom, couriers only, etc.)
    const {
        controlState,
        toggleAutoZoom,
        toggleCouriersOnly,
        toggleUrgentArmyOnly,
        toggleCouriersLargeView,
    } = useMapPreferences(preferenceScope);

    // Handle map ready
    const handleMapReady = useCallback(
        (map: H.Map, platform: H.service.Platform, ui: H.ui.UI, layers: H.service.DefaultLayers) => {
            uiRef.current = ui;
            setDefaultLayers(layers);
            setPlatformInstance(platform);

            // Initialize managers with UI for tooltips
            jobMarkerManagerRef.current = new JobMarkerManager(map, ui, onMarkerClick);
            courierMarkerManagerRef.current = new DispatchCourierMarkerManager(map, ui);
        },
        [onMarkerClick]
    );

    // Initialize HERE Map
    const { mapContainerRef, map, isLoading, isReady, error: mapError } = useHereMap({
        center: mapCenter,
        zoom: mapZoom,
        onMapReady: handleMapReady,
    });

    // Keep map ref in sync for use in async callbacks
    useEffect(() => {
        mapInstanceRef.current = map;
    }, [map]);

    // Mount a host element *inside* the HERE map container and portal the control
    // rails into it, so they render within the map's own (isolated) stacking context.
    // This is the documented best practice for custom map controls — placing them in
    // the map's control layer rather than as an absolutely-positioned external sibling
    // — and reliably keeps them above HERE's ~1001 info-bubble overlays instead of
    // fighting sibling z-index ordering. The host is pointer-events:none so map
    // gestures pass through; each control rail re-enables pointer events on itself.
    const [controlsHost, setControlsHost] = useState<HTMLDivElement | null>(null);
    useEffect(() => {
        const container = mapContainerRef.current;
        if (!isReady || !container) return undefined;

        const host = document.createElement('div');
        host.setAttribute('data-testid', 'dispatch-map-controls-host');
        host.style.position = 'absolute';
        host.style.inset = '0';
        host.style.zIndex = '1002'; // above HERE's info-bubble / tooltip overlays (~1001)
        host.style.pointerEvents = 'none';
        container.appendChild(host);
        setControlsHost(host);

        return () => {
            host.remove();
            setControlsHost(null);
        };
    }, [isReady]);

    // Get map bounds for courier query
    const getMapBounds = useCallback(() => {
        if (!map) return null;

        const viewBounds = map.getViewModel().getLookAtData().bounds;
        if (!viewBounds) return null;

        const bounds = viewBounds.getBoundingBox();
        if (!bounds) return null;

        return {
            minLng: bounds.getLeft(),
            minLat: bounds.getBottom(),
            maxLng: bounds.getRight(),
            maxLat: bounds.getTop(),
        };
    }, [map]);

    // Fetch courier positions
    const { data: couriers = [], refetch: refetchCouriers } = useQuery({
        queryKey: ['dispatch', 'couriers', showAvailableCouriers],
        queryFn: async () => {
            const bounds = getMapBounds();
            if (!bounds) {
                // Use default bounds based on map center
                const center = mapCenter || getDefaultMapCenter();
                const offset = 0.5;
                return getAvailableCourierLocations(
                    center.lng - offset,
                    center.lat - offset,
                    center.lng + offset,
                    center.lat + offset
                );
            }
            return getAvailableCourierLocations(
                bounds.minLng,
                bounds.minLat,
                bounds.maxLng,
                bounds.maxLat
            );
        },
        enabled: isReady && showAvailableCouriers,
        refetchInterval: COURIER_REFRESH_INTERVAL_MS,
        staleTime: COURIER_REFRESH_INTERVAL_MS - 5000,
    });

    // Update job markers when jobs change
    useEffect(() => {
        if (!jobMarkerManagerRef.current || !isReady) return;

        // Don't show job markers in couriers-only or large-view mode
        if (controlState.couriersOnlyEnabled || controlState.couriersLargeViewEnabled) {
            jobMarkerManagerRef.current.clearMarkers();
            return;
        }

        const isShowingCourierJobs = Boolean(
            currentJob?.assignedCourier && jobs && jobs.length > 1
        );

        jobMarkerManagerRef.current.updateMarkers(jobs || [], currentJob, isShowingCourierJobs).then(_ => {
            if (!jobMarkerManagerRef.current) return;

            // Auto-fit if enabled
            if (controlState.autoZoomEnabled && jobMarkerManagerRef.current.getMarkerCount() > 0) {
                const courierGroup = showAvailableCouriers
                    ? courierMarkerManagerRef.current?.getMarkerGroup()
                    : undefined;
                jobMarkerManagerRef.current.fitMapToMarkers(courierGroup);
            }
        });
    }, [jobs, currentJob, isReady, controlState.couriersOnlyEnabled, controlState.couriersLargeViewEnabled, controlState.autoZoomEnabled, showAvailableCouriers]);

    // Update courier markers when couriers or view mode changes; clear when couriers panel is off
    useEffect(() => {
        if (!courierMarkerManagerRef.current || !isReady) return;

        if (!showAvailableCouriers) {
            courierMarkerManagerRef.current.clearMarkers();
            return;
        }

        courierMarkerManagerRef.current.setAutoZoom(controlState.autoZoomEnabled);
        courierMarkerManagerRef.current.setLastDeliveryMode(courierFlagLastDelivery);
        courierMarkerManagerRef.current.updateMarkers(
            couriers,
            controlState.couriersLargeViewEnabled ? false : controlState.urgentArmyOnlyEnabled,
            controlState.couriersLargeViewEnabled
        );
    }, [couriers, isReady, showAvailableCouriers, controlState.urgentArmyOnlyEnabled, controlState.couriersLargeViewEnabled, controlState.autoZoomEnabled, courierFlagLastDelivery]);

    // Refetch couriers on map view change
    useEffect(() => {
        if (!map || !showAvailableCouriers) return;

        let debounceTimer: NodeJS.Timeout;

        const handleMapViewChange = () => {
            // Debounce the refetch
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(async () => {
                await refetchCouriers();
            }, 500);
        };

        map.addEventListener('mapviewchangeend', handleMapViewChange);

        return () => {
            map.removeEventListener('mapviewchangeend', handleMapViewChange);
            clearTimeout(debounceTimer);
        };
    }, [map, showAvailableCouriers, refetchCouriers]);

    // Fetch envelope when clearListId changes (async-defer-await)
    const { data: envelope } = useQuery({
        queryKey: queryKeys.dispatch.clearListEnvelope(clearListId!),
        queryFn: ({ signal }) => getClearListEnvelope(clearListId!, { signal }),
        enabled: !!clearListId && isReady,
    });

    // Apply envelope bounds to map when data arrives
    const applyEnvelope = useEffectEvent((data: NonNullable<typeof envelope>) => {
        if (!mapInstanceRef.current) return;

        const bounds = new H.geo.Rect(
            data.maximumLatitude,
            data.minimumLongitude,
            data.minimumLatitude,
            data.maximumLongitude
        );

        mapInstanceRef.current.getViewModel().setLookAtData({ bounds });
        onEnvelopeUpdate?.(data);
    });
    useEffect(() => {
        if (envelope) applyEnvelope(envelope);
    }, [envelope]);

    // Update marker click callback when it changes
    useEffect(() => {
        if (jobMarkerManagerRef.current && onMarkerClick) {
            jobMarkerManagerRef.current.setOnMarkerClick(onMarkerClick);
        }
    }, [onMarkerClick]);

    // Cleanup
    useEffect(() => {
        return () => {
            jobMarkerManagerRef.current?.dispose();
            courierMarkerManagerRef.current?.dispose();
        };
    }, []);

    return (
        <Box className={styles.dispatchMapComponent}>
            {isLoading && (
                // Mantine has no indeterminate bar; an animated full-width track is
                // the busy affordance, named for assistive tech. Positioning stays in
                // the CSS module (.loadingBar) — it was already there.
                <Progress
                    value={100}
                    animated
                    size="xs"
                    aria-label="Loading map data"
                    className={styles.loadingBar}
                />
            )}
            <Box className={styles.dispatchMapContainer}>
                {mapError && (
                    <Text role="alert" fz="sm" c="dimmed" ta="center" className={styles.loadingOverlay}>
                        Couldn't load the map. Refresh the page to try again.
                    </Text>
                )}
                {/* HERE Maps renders info bubbles / tooltips inside this container at a
                    high z-index (~1001). Isolate its stacking context so those overlays
                    can never paint over the surrounding app chrome, and host the control
                    rails inside it via a portal (see the controlsHost effect above) so
                    they sit above HERE's overlays within the same context. position is
                    relative so the portal host anchors to this element. */}
                <Box
                    ref={mapContainerRef}
                    className={styles.mapContainer}
                    data-testid="dispatch-map-wrapper"
                    // Inline, not the CSS module: HERE's bubbles need this stacking
                    // context and the test asserts it with toHaveStyle, which cannot
                    // see CSS-module classes (mocked to {} in Jest).
                    style={{isolation: 'isolate', position: 'relative'}}
                />
                {controlsHost &&
                    createPortal(
                        <>
                            <MapZoomViewControls map={map} platform={platformInstance} defaultLayers={defaultLayers}/>
                            <MapControlButtons
                                controlState={controlState}
                                onToggleAutoZoom={toggleAutoZoom}
                                onToggleCouriersOnly={toggleCouriersOnly}
                                onToggleUrgentArmyOnly={toggleUrgentArmyOnly}
                                onToggleCouriersLargeView={toggleCouriersLargeView}
                            />
                        </>,
                        controlsHost
                    )}
            </Box>
        </Box>
    );
}

export default DispatchMap;
