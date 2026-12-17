import type {CSSProperties} from 'react';

/** Mantine colour names a tenant can pick for a speed (tucJobType.DispatchColour). */
export const SPEED_COLOUR_NAMES = [
    'red', 'pink', 'grape', 'violet', 'indigo', 'blue', 'cyan', 'teal', 'green', 'lime', 'yellow', 'orange', 'gray',
] as const;

export type SpeedColourName = typeof SPEED_COLOUR_NAMES[number];

export function isSpeedColour(value: string | undefined | null): value is SpeedColourName {
    return !!value && (SPEED_COLOUR_NAMES as readonly string[]).includes(value);
}

/** Row custom properties consumed by `.row[data-variant='speed']`; unknown names style nothing. */
export function speedColourStyle(colour: string | undefined): CSSProperties | undefined {
    if (!isSpeedColour(colour)) return undefined;
    return {
        '--speed-bg': `var(--mantine-color-${colour}-light)`,
        '--speed-bg-hover': `var(--mantine-color-${colour}-light-hover)`,
        '--speed-border': `var(--mantine-color-${colour}-5)`,
        '--speed-text': `var(--mantine-color-${colour}-light-color)`,
    } as CSSProperties;
}
