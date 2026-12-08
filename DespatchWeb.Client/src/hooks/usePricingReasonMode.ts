import {useEffect, useState} from 'react';
import {getTenantPricingReasonMode, type PricingReasonMode} from '../api/tenantSettingsApi';

let loaded: PricingReasonMode | null = null;
let inflight: Promise<PricingReasonMode> | null = null;

function load(): Promise<PricingReasonMode> {
    inflight ??= getTenantPricingReasonMode()
        .then((mode) => {
            loaded = mode;
            return mode;
        })
        .catch((err: unknown) => {
            console.error('Failed to load the pricing reason setting:', err);
            return 'optional' as const;
        })
        .finally(() => {
            inflight = null;
        });
    return inflight;
}

/** Test seam: forgets the loaded setting so the next mount reloads. */
export function resetPricingReasonMode(): void {
    loaded = null;
    inflight = null;
}

/**
 * Whether the tenant requires a reason on manual price, charge and mileage changes. Fetched once and
 * shared; optional until it loads (and if it fails), since the server enforces the rule either way.
 */
export function usePricingReasonMode(): PricingReasonMode {
    const [mode, setMode] = useState<PricingReasonMode>(loaded ?? 'optional');

    useEffect(() => {
        if (loaded) {
            setMode(loaded);
            return;
        }
        let cancelled = false;
        void load().then((next) => {
            if (!cancelled) setMode(next);
        });
        return () => {
            cancelled = true;
        };
    }, []);

    return mode;
}
