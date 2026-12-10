/**
 * useHereMap Hook
 *
 * Manages HERE Maps initialization and lifecycle for the dispatch map.
 */

import React, { useRef, useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { queryKeys } from '../../../api';
import { getHereMapsKey } from '../../../api/configApi';
import { DEFAULT_MAP_ZOOM } from './DispatchMap.types';
import { getDefaultMapCenter } from '../here-map/HereMap.types';
import { loadHereSdk } from '../../../utils/loadHereSdk';


interface UseHereMapOptions {
    center?: { lat: number; lng: number };
    zoom?: number;
    onMapReady?: (map: H.Map, platform: H.service.Platform, ui: H.ui.UI, defaultLayers: H.service.DefaultLayers) => void;
}

interface UseHereMapReturn {
    mapContainerRef: React.RefObject<HTMLDivElement | null>;
    map: H.Map | null;
    platform: H.service.Platform | null;
    ui: H.ui.UI | null;
    isLoading: boolean;
    isReady: boolean;
    error: Error | null;
}

export function useHereMap({
    center,
    zoom = DEFAULT_MAP_ZOOM,
    onMapReady,
}: UseHereMapOptions = {}): UseHereMapReturn {
    const mapContainerRef = useRef<HTMLDivElement | null>(null);
    const mapRef = useRef<H.Map | null>(null);
    const platformRef = useRef<H.service.Platform | null>(null);
    const uiRef = useRef<H.ui.UI | null>(null);
    const [isReady, setIsReady] = useState(false);
    const [error, setError] = useState<Error | null>(null);

    // Use refs for callbacks and initial values to keep init effect stable
    const onMapReadyRef = useRef(onMapReady);
    onMapReadyRef.current = onMapReady;
    const centerRef = useRef(center);
    centerRef.current = center;
    const zoomRef = useRef(zoom);
    zoomRef.current = zoom;

    // Fetch API key
    const { data: apiKey, isLoading: isLoadingKey, isError: keyErrored, isSuccess: keySettled } = useQuery({
        queryKey: queryKeys.hereMaps.apiKey,
        queryFn: getHereMapsKey,
        staleTime: Infinity,
        gcTime: Infinity,
    });

    // Initialize map when API key and container are ready
    useEffect(() => {
        if (!apiKey || !mapContainerRef.current || mapRef.current) {
            return;
        }

        let isMounted = true;

        const initMap = async () => {
            try {
                await loadHereSdk();
                if (!isMounted || !mapContainerRef.current) return;

                // Initialize platform
                const platform = new H.service.Platform({
                    apikey: apiKey,
                });

                if (!isMounted || !mapContainerRef.current) return;

                const defaultCenter = centerRef.current || getDefaultMapCenter();
                const engineType = H.Map.EngineType['HARP'];

                // Initialize the default map layers with HARP engine
                const defaultLayers = platform.createDefaultLayers({ engineType });

                // Create map instance using raster base layer (no labels/place names)
                const map = new H.Map(
                    mapContainerRef.current,
                    defaultLayers.raster.normal.base,
                    {
                        zoom: zoomRef.current,
                        center: defaultCenter,
                        engineType: engineType,
                    }
                );

                // Add map behavior (pan/zoom)
                const behavior = new H.mapevents.Behavior(
                    new H.mapevents.MapEvents(map)
                );

                // Add UI components (ScaleBar etc.). Zoom and map-settings are
                // rendered as MUI controls instead — see MapZoomViewControls.
                const ui = H.ui.UI.createDefault(map, defaultLayers);
                ui.removeControl('zoom');
                ui.removeControl('mapsettings');
                behavior.disable(H.mapevents.Behavior.Feature.FRACTIONAL_ZOOM);

                platformRef.current = platform;
                mapRef.current = map;
                uiRef.current = ui;
                setIsReady(true);

                if (onMapReadyRef.current) {
                    onMapReadyRef.current(map, platform, ui, defaultLayers);
                }
            } catch (err) {
                if (isMounted) {
                    setError(
                        err instanceof Error ? err : new Error('Failed to initialize map')
                    );
                }
            }
        };

        void initMap();

        return () => {
            isMounted = false;
        };
    }, [apiKey]);

    // Handle window resize
    useEffect(() => {
        if (!mapRef.current) return;

        const handleResize = () => mapRef.current?.getViewPort().resize();
        window.addEventListener('resize', handleResize, { passive: true });

        return () => {
            window.removeEventListener('resize', handleResize);
        };
    }, [isReady]);

    // Dispose map on unmount
    useEffect(() => {
        return () => {
            if (mapRef.current) {
                try {
                    mapRef.current.dispose();
                } catch {
                    // Ignore disposal errors during cleanup
                }
                mapRef.current = null;
            }
            platformRef.current = null;
            uiRef.current = null;
        };
    }, []);

    // Update center when prop changes
    useEffect(() => {
        if (mapRef.current && center) {
            mapRef.current.setCenter(center);
        }
    }, [center]);

    // Update zoom when prop changes
    useEffect(() => {
        if (mapRef.current && zoom) {
            mapRef.current.setZoom(zoom);
        }
    }, [zoom]);

    // Without a key the map can never initialise, so a failed key fetch ends loading as an error. An
    // empty key from the server counts too.
    const keyFailed = keyErrored || (keySettled && !apiKey);
    const failure = error ?? (keyFailed ? new Error('Failed to load the HERE Maps API key') : null);

    return {
        mapContainerRef,
        map: mapRef.current,
        platform: platformRef.current,
        ui: uiRef.current,
        isLoading: isLoadingKey || (!isReady && !failure),
        isReady,
        error: failure,
    };
}
