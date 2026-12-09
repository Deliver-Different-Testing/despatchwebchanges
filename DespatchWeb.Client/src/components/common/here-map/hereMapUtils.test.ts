import {applyMapTheme, createMapTooltipElement, removeStaleMarkers, safeRemoveObject, safeRemoveObjects} from './hereMapUtils';

describe('safeRemoveObject', () => {
    it('does nothing when target is null', () => {
        expect(() => safeRemoveObject(null, {} as H.map.Object)).not.toThrow();
    });

    it('does nothing when object is null', () => {
        const target = {removeObject: vi.fn()};
        safeRemoveObject(target, null);
        expect(target.removeObject).not.toHaveBeenCalled();
    });

    it('delegates to target.removeObject when both are set', () => {
        const target = {removeObject: vi.fn()};
        const obj = {id: 'x'} as unknown as H.map.Object;
        safeRemoveObject(target, obj);
        expect(target.removeObject).toHaveBeenCalledWith(obj);
    });

    it('swallows IllegalOperationError-style throws and logs a warning', () => {
        const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
        const target = {
            removeObject: vi.fn(() => {
                const e = new Error('H.map.Group#removeObject object not found');
                e.name = 'IllegalOperationError';
                throw e;
            }),
        };

        expect(() => safeRemoveObject(target, {} as H.map.Object)).not.toThrow();
        expect(warnSpy).toHaveBeenCalled();
        warnSpy.mockRestore();
    });
});

describe('safeRemoveObjects', () => {
    it('does nothing when target is null', () => {
        expect(() => safeRemoveObjects(null, [{} as H.map.Object])).not.toThrow();
    });

    it('does nothing for empty array', () => {
        const target = {removeObjects: vi.fn()};
        safeRemoveObjects(target as never, []);
        expect(target.removeObjects).not.toHaveBeenCalled();
    });

    it('does nothing when objs is null/undefined', () => {
        const target = {removeObjects: vi.fn()};
        safeRemoveObjects(target as never, null);
        safeRemoveObjects(target as never, undefined);
        expect(target.removeObjects).not.toHaveBeenCalled();
    });

    it('delegates to removeObjects for non-empty arrays', () => {
        const target = {removeObjects: vi.fn()};
        const items = [{id: 'a'}, {id: 'b'}];
        safeRemoveObjects(target as never, items as never);
        expect(target.removeObjects).toHaveBeenCalledWith(items);
    });

    it('falls back to per-object removal when the batch throws', () => {
        const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
        const removeObject = vi.fn();
        const target = {
            removeObjects: vi.fn(() => {
                throw new Error('one stale entry breaks the whole batch');
            }),
            removeObject,
        };
        const items = [{id: 'a'}, {id: 'b'}, {id: 'c'}];

        safeRemoveObjects(target as never, items as never);

        expect(removeObject).toHaveBeenCalledTimes(3);
        expect(removeObject).toHaveBeenNthCalledWith(1, items[0]);
        expect(removeObject).toHaveBeenNthCalledWith(2, items[1]);
        expect(removeObject).toHaveBeenNthCalledWith(3, items[2]);
        warnSpy.mockRestore();
    });

    it('per-object fallback continues past a single failing item', () => {
        const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
        const removeObject = vi
            .fn()
            .mockImplementationOnce(() => {})
            .mockImplementationOnce(() => {
                throw new Error('stale');
            })
            .mockImplementationOnce(() => {});
        const target = {
            removeObjects: vi.fn(() => {
                throw new Error('batch failed');
            }),
            removeObject,
        };

        const items = [{id: 'a'}, {id: 'b'}, {id: 'c'}];
        safeRemoveObjects(target as never, items as never);

        expect(removeObject).toHaveBeenCalledTimes(3);
        warnSpy.mockRestore();
    });
});

describe('createMapTooltipElement', () => {
    it('attaches a hidden InfoWindow-style bubble to the map container', () => {
        const element = document.createElement('div');

        const tooltip = createMapTooltipElement({getElement: () => element});

        expect(element.firstElementChild).toBe(tooltip);
        expect(tooltip.className).toBe('gm-style-iw-wrapper');
        expect(tooltip.style.display).toBe('none');
        expect(tooltip.querySelector('.gm-style-iw-content')).not.toBeNull();
        expect(tooltip.querySelector('.gm-style-iw-tail')).not.toBeNull();
    });

    it('still returns the bubble when the map has no container yet', () => {
        expect(() => createMapTooltipElement({getElement: () => null})).not.toThrow();
    });
});

describe('removeStaleMarkers', () => {
    it('removes the markers whose ids are gone, in one batch, and keeps the rest', () => {
        const group = {removeObjects: vi.fn()};
        const markers = new Map<number, {marker?: unknown}>([
            [1, {marker: 'one'}],
            [2, {marker: 'two'}],
            [3, {marker: 'three'}],
        ]);

        removeStaleMarkers(markers as never, new Set([2]), group as never);

        expect(group.removeObjects).toHaveBeenCalledTimes(1);
        expect(group.removeObjects).toHaveBeenCalledWith(['one', 'three']);
        expect([...markers.keys()]).toEqual([2]);
    });

    it('forgets an entry that never got a marker without asking the map to remove it', () => {
        const group = {removeObjects: vi.fn()};
        const markers = new Map<number, {marker?: unknown}>([[1, {}]]);

        removeStaleMarkers(markers as never, new Set<number>(), group as never);

        expect(group.removeObjects).not.toHaveBeenCalled();
        expect(markers.size).toBe(0);
    });

    it('leaves the map alone when nothing is stale', () => {
        const group = {removeObjects: vi.fn()};
        const markers = new Map<number, {marker?: unknown}>([[1, {marker: 'one'}]]);

        removeStaleMarkers(markers as never, new Set([1]), group as never);

        expect(group.removeObjects).not.toHaveBeenCalled();
        expect(markers.size).toBe(1);
    });
});


describe('map theming', () => {
    it('builds tooltip chrome from map theme variables, with white as the fallback', () => {
        const el = document.createElement('div');
        const tooltip = createMapTooltipElement({getElement: () => el});

        expect(tooltip.innerHTML).toContain('var(--map-surface, white)');
        expect(tooltip.innerHTML).toContain('var(--map-on-surface');
    });

    it('applyMapTheme sets distinct dark and light surfaces and tolerates a missing element', () => {
        const el = document.createElement('div');
        applyMapTheme(el, 'light');
        const light = el.style.getPropertyValue('--map-surface');
        applyMapTheme(el, 'dark');

        expect(el.dataset.mapTheme).toBe('dark');
        expect(el.style.getPropertyValue('--map-surface')).not.toBe(light);
        expect(el.style.getPropertyValue('--map-outline')).not.toBe('transparent');
        expect(() => applyMapTheme(null, 'dark')).not.toThrow();
    });
});
