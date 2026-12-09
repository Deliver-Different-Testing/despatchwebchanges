import {useCallback, useEffect, useEffectEvent, useMemo, useState} from 'react';
import {useLocalStorage} from '@mantine/hooks';
import {availableColumns, DEFAULT_COLUMN_WIDTHS, orderColumns} from './jobListColumns';
import {jobListStorageKey, loadJobListColumnsFromServer, persistJobListColumnsToServer} from './jobListPreferences';

export function useJobListColumnPrefs(storagePrefix: string, isUsCustomer: boolean | undefined, isJobSearchPage: boolean) {
    const getStorageKey = useCallback(
        (suffix: string): string => jobListStorageKey(storagePrefix, suffix),
        [storagePrefix],
    );
    const [columnWidths, setColumnWidths] = useLocalStorage<Record<string, number>>({
        key: getStorageKey('columnWidths'),
        defaultValue: {...DEFAULT_COLUMN_WIDTHS},
        // A saved width map only covers the columns the user actually resized,
        // so it layers over the defaults rather than replacing them.
        deserialize: (value) => {
            try {
                return value ? {...DEFAULT_COLUMN_WIDTHS, ...JSON.parse(value)} : {...DEFAULT_COLUMN_WIDTHS};
            } catch {
                return {...DEFAULT_COLUMN_WIDTHS};
            }
        },
        getInitialValueInEffect: false,
    });
    const [columnOrder, setColumnOrder] = useLocalStorage<string[]>({
        key: getStorageKey('columnOrder'),
        defaultValue: [],
        getInitialValueInEffect: false,
    });
    const [hiddenColumns, setHiddenColumns] = useLocalStorage<string[]>({
        key: getStorageKey('hiddenColumns'),
        defaultValue: [],
        getInitialValueInEffect: false,
    });
    // "Edit columns" mode for this list's own column editor — local to this
    // panel instance, opened from its own toolbar button.
    const [columnEditMode, setColumnEditMode] = useState(false);
    const applyServerColumnPrefs = useEffectEvent((prefs: NonNullable<Awaited<ReturnType<typeof loadJobListColumnsFromServer>>>) => {
        setColumnOrder(prefs.columnOrder);
        setColumnWidths({...DEFAULT_COLUMN_WIDTHS, ...prefs.columnWidths});
        setHiddenColumns(prefs.hiddenColumns);
    });
    useEffect(() => {
        let cancelled = false;
        loadJobListColumnsFromServer(storagePrefix).then((prefs) => {
            if (cancelled || !prefs) return;
            applyServerColumnPrefs(prefs);
        }).catch((error) => console.error(`Failed to load job list columns (${storagePrefix}) from server:`, error));
        return () => {
            cancelled = true;
        };
    }, [storagePrefix]);

    const handleColumnWidthsChange = useCallback((widths: Record<string, number>) => {
        setColumnWidths(widths);
    }, [setColumnWidths]);

    const handleResetColumns = useCallback(() => {
        const defaults = {columnWidths: {...DEFAULT_COLUMN_WIDTHS}, columnOrder: [] as string[], hiddenColumns: [] as string[]};
        setColumnWidths(defaults.columnWidths);
        setColumnOrder(defaults.columnOrder);
        setHiddenColumns(defaults.hiddenColumns);
        persistJobListColumnsToServer(storagePrefix, defaults);
    }, [storagePrefix, setColumnWidths, setColumnOrder, setHiddenColumns]);

    const handleEditColumns = useCallback(() => setColumnEditMode(true), []);

    const handleDoneEditingColumns = useCallback(() => {
        setColumnEditMode(false);
        persistJobListColumnsToServer(storagePrefix, {columnOrder, columnWidths, hiddenColumns});
    }, [storagePrefix, columnOrder, columnWidths, hiddenColumns]);

    // Every configurable column for this tenant/page, in the user's order —
    // what the editor lists. The table then drops the hidden ones.
    const editorColumns = useMemo(
        () => orderColumns(availableColumns(isUsCustomer, isJobSearchPage), columnOrder),
        [isUsCustomer, isJobSearchPage, columnOrder],
    );
    const tableColumns = useMemo(
        () => editorColumns.filter(col => col.locked || !hiddenColumns.includes(col.key)),
        [editorColumns, hiddenColumns],
    );

    return {
        columnWidths, setColumnWidths, columnOrder, setColumnOrder, hiddenColumns, setHiddenColumns,
        columnEditMode, editorColumns, tableColumns,
        handleColumnWidthsChange, handleResetColumns, handleEditColumns, handleDoneEditingColumns,
    };
}
