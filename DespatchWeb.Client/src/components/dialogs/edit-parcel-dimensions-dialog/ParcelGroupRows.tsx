import React, {type RefObject} from 'react';
import {ActionIcon, Badge, Group, NumberInput, Table, Text, TextInput, Tooltip} from '@mantine/core';
import {ChevronDown, ChevronUp, Minus, Plus, Trash2} from 'lucide-react';
import {Icon} from '../../common/icon/Icon';
import classes from './EditParcelDimensionsDialog.module.css';
import type {ParcelGroup, ParcelGroupField, ParcelItemType, PendingRemoval} from './parcelGroups';

const MAX_NAME_LENGTH = 50;

/** One numeric cell of the dimensions grid — same field, different measurement. */
function DimensionCell({value, disabled, label, step = 0.01, onChange}: {
    value: string | number;
    disabled?: boolean;
    /** Names the input where the column header cannot — Weight and Volume. */
    label?: string;
    step?: number;
    onChange: (value: string) => void;
}) {
    return (
        <Table.Td>
            <NumberInput
                size="sm"
                min={0}
                step={step}
                /* The grid is dense and every cell is numeric; the steppers would
                   double the visual weight of the row for no reach they do not
                   already have from the keyboard. */
                hideControls
                disabled={disabled}
                aria-label={label}
                value={value}
                onChange={next => onChange(String(next))}
                placeholder="—"
            />
        </Table.Td>
    );
}

interface ParcelGroupRowsProps {
    group: ParcelGroup;
    readOnly: boolean;
    itemTypes: ParcelItemType[];
    updateGroup: (id: string, field: ParcelGroupField, value: string) => void;
    adjustQty: (id: string, delta: number) => void;
    deleteGroup: (id: string) => void;
    toggleBarcodes: (id: string) => void;
    insertBarcode: (groupId: string, beforeKey: string) => void;
    updateBarcode: (id: string, key: string, value: string) => void;
    requestRemoval: (removal: PendingRemoval) => void;
    removeButtonRefs: RefObject<Map<string, HTMLButtonElement>>;
    barcodeInputRefs: RefObject<Map<string, HTMLInputElement>>;
    toggleButtonRefs: RefObject<Map<string, HTMLButtonElement>>;
}

export function ParcelGroupRows({
    group: g,
    readOnly,
    itemTypes,
    updateGroup,
    adjustQty,
    deleteGroup,
    toggleBarcodes,
    insertBarcode,
    updateBarcode,
    requestRemoval,
    removeButtonRefs,
    barcodeInputRefs,
    toggleButtonRefs,
}: ParcelGroupRowsProps) {
    return (
        <>
        <Table.Tr>
            <Table.Td>
                <TextInput
                    size="sm"
                    disabled={readOnly}
                    value={g.itemName}
                    onChange={e => updateGroup(g.id, 'itemName', e.currentTarget.value)}
                    placeholder="Name"
                    aria-label="Name"
                    maxLength={MAX_NAME_LENGTH}
                />
                {itemTypes.length > 0 && (
                    <Group gap={4} mt={4}>
                        {itemTypes.map((t) => (
                            <Badge key={t.name} size="xs" variant="light" color="blue">
                                {t.name} ×{t.quantity}
                            </Badge>
                        ))}
                    </Group>
                )}
            </Table.Td>
            <DimensionCell
                value={g.length}
                disabled={readOnly}
                label="Length"
                onChange={value => updateGroup(g.id, 'length', value)}
            />
            <DimensionCell
                value={g.depth}
                disabled={readOnly}
                label="Width"
                onChange={value => updateGroup(g.id, 'depth', value)}
            />
            <DimensionCell
                value={g.height}
                disabled={readOnly}
                label="Height"
                onChange={value => updateGroup(g.id, 'height', value)}
            />
            <DimensionCell
                value={g.weight}
                disabled={readOnly}
                label="Weight"
                step={0.001}
                onChange={value => updateGroup(g.id, 'weight', value)}
            />
            <DimensionCell
                value={g.cubic}
                disabled={readOnly}
                label="Volume"
                step={0.001}
                onChange={value => updateGroup(g.id, 'cubic', value)}
            />
            <Table.Td>
                <Group gap={4} justify="center" wrap="nowrap">
                    <ActionIcon
                        variant="subtle"
                        color="gray"
                        size="sm"
                        aria-label="Decrease quantity"
                        onClick={() => adjustQty(g.id, -1)}
                        disabled={readOnly || g.barcodes.length <= 1}
                    >
                        <Icon lucide={Minus} size={16}/>
                    </ActionIcon>
                    <Text fz="sm" ta="center" style={{minWidth: 20}}>
                        {g.barcodes.length}
                    </Text>
                    <ActionIcon
                        variant="subtle"
                        color="gray"
                        size="sm"
                        aria-label="Increase quantity"
                        onClick={() => adjustQty(g.id, 1)}
                        disabled={readOnly}
                    >
                        <Icon lucide={Plus} size={16}/>
                    </ActionIcon>
                </Group>
            </Table.Td>
            <Table.Td>
                <Group gap={2} wrap="nowrap">
                    <Tooltip label="Delete row">
                        {/* A disabled control emits no pointer events, so the
                            tooltip needs something of its own to hang on. */}
                        <span>
                            <ActionIcon
                                variant="subtle"
                                color="red"
                                size="sm"
                                aria-label="Delete row"
                                onClick={() => deleteGroup(g.id)}
                                disabled={readOnly}
                            >
                                <Icon lucide={Trash2} size={16}/>
                            </ActionIcon>
                        </span>
                    </Tooltip>
                    <Tooltip label={g.expandedBarcodes ? 'Hide barcodes' : 'Show barcodes'}>
                        <ActionIcon
                            ref={el => {
                                if (el) toggleButtonRefs.current.set(g.id, el);
                                else toggleButtonRefs.current.delete(g.id);
                            }}
                            variant="subtle"
                            color="gray"
                            size="sm"
                            aria-label={g.expandedBarcodes ? 'Hide barcodes' : 'Show barcodes'}
                            aria-expanded={g.expandedBarcodes}
                            onClick={() => toggleBarcodes(g.id)}
                        >
                            <Icon lucide={g.expandedBarcodes ? ChevronUp : ChevronDown} size={16}/>
                        </ActionIcon>
                    </Tooltip>
                </Group>
            </Table.Td>
        </Table.Tr>

        {g.expandedBarcodes && g.barcodes.map((barcode, i) => (
            <Table.Tr key={barcode.key} className={classes.seamRow}>
                <Table.Td pl={32}>
                    <Tooltip label="Add parcel here">
                        <span className={classes.seam}>
                            <ActionIcon
                                className={classes.insert}
                                variant="default"
                                radius="xl"
                                size={24}
                                aria-label={barcode.value ? `Add parcel before parcel ${barcode.value}` : `Add parcel before item ${i + 1}`}
                                onClick={() => insertBarcode(g.id, barcode.key)}
                                disabled={readOnly}
                            >
                                <Icon lucide={Plus} size={14}/>
                            </ActionIcon>
                        </span>
                    </Tooltip>
                    <Text fz="xs" c="dimmed">Item {i + 1}</Text>
                </Table.Td>
                <Table.Td colSpan={6}>
                    <TextInput
                        ref={el => {
                            if (el) barcodeInputRefs.current.set(barcode.key, el);
                            else barcodeInputRefs.current.delete(barcode.key);
                        }}
                        size="sm"
                        disabled={readOnly}
                        value={barcode.value}
                        onChange={e => updateBarcode(g.id, barcode.key, e.currentTarget.value)}
                        label="Barcode"
                    />
                </Table.Td>
                <Table.Td>
                    <Tooltip label="Remove parcel">
                        <span>
                            <ActionIcon
                                ref={el => {
                                    if (el) removeButtonRefs.current.set(barcode.key, el);
                                    else removeButtonRefs.current.delete(barcode.key);
                                }}
                                variant="subtle"
                                color="red"
                                size="sm"
                                aria-label={barcode.value ? `Remove parcel ${barcode.value}` : `Remove item ${i + 1}`}
                                onClick={() => requestRemoval({groupId: g.id, key: barcode.key, barcode: barcode.value, itemNumber: i + 1})}
                                disabled={readOnly || g.barcodes.length <= 1}
                            >
                                <Icon lucide={Trash2} size={16}/>
                            </ActionIcon>
                        </span>
                    </Tooltip>
                </Table.Td>
            </Table.Tr>
        ))}
        </>
    );
}
