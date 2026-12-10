import type {ILayout} from '../../../types/interfaces/layout.interfaces';

const isRecord = (value: unknown): value is Record<string, unknown> =>
    typeof value === 'object' && value !== null;

export function isLayoutBody(value: unknown): value is ILayout['layout'] {
    return isRecord(value) && Array.isArray(value.columns);
}

/** Layouts come from localStorage and the server, so a stale or hand-edited entry must not reach the renderer. */
export function isLayout(value: unknown): value is ILayout {
    return isRecord(value) && typeof value.name === 'string' && value.name !== '' && isLayoutBody(value.layout);
}
