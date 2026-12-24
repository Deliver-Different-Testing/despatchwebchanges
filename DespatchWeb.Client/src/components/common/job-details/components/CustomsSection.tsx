/**
 * CustomsSection - read-only customs details of an international job. Renders nothing for jobs without customs,
 * and nothing if they can't be loaded.
 */

import React from 'react';
import {Box, Paper, SimpleGrid, Table, Text} from '@mantine/core';
import {useQuery} from '@tanstack/react-query';
import {Globe} from 'lucide-react';
import {getJobCustoms} from '../../../../api/jobApi';
import {cardContainerProps} from '../JobDetails.styles';
import {SectionHeader} from './SectionHeader';

const cellStyle: React.CSSProperties = {paddingBlock: 6, paddingInline: 12, fontSize: '0.8125rem'};
const headerCellStyle: React.CSSProperties = {
    ...cellStyle,
    fontWeight: 600,
    fontSize: '0.75rem',
    color: 'var(--mantine-color-dimmed)',
};

/** PERSONAL_EFFECTS -> Personal effects */
const label = (code: string) => code.charAt(0) + code.slice(1).toLowerCase().replace(/_/g, ' ');

function Field({name, value}: {name: string; value: React.ReactNode}) {
    return (
        <Box>
            <Text c="dimmed" style={{fontSize: '0.75rem', fontWeight: 600}}>{name}</Text>
            <Text style={{fontSize: '0.8125rem'}}>{value || '—'}</Text>
        </Box>
    );
}

export const CustomsSection = React.memo(function CustomsSection({jobId}: {jobId: number}) {
    const {data} = useQuery({
        queryKey: ['job-customs', jobId],
        queryFn: ({signal}) => getJobCustoms(jobId, {signal}),
        staleTime: 60_000,
    });
    if (!data) return null;

    const {header, lines} = data;

    return (
        <Paper {...cardContainerProps}>
            <SectionHeader lucide={Globe} title="Customs" subtitle={header.isDocuments ? 'Documents' : 'Goods'}/>
            <SimpleGrid cols={2} spacing="xs" p="sm">
                <Field name="Total customs value"
                       value={`${header.totalCustomsValue.toFixed(2)} ${header.currency ?? ''}`.trim()}/>
                <Field name="Reason for export" value={header.reasonForExport && label(header.reasonForExport)}/>
                <Field name="Duties paid by" value={label(header.dutiesPaymentType)}/>
                <Field name="Terms of sale" value={header.termsOfSale}/>
                {header.dutiesAccountNumber && <Field name="Duties account" value={header.dutiesAccountNumber}/>}
                {header.documentDescription && <Field name="Document description" value={header.documentDescription}/>}
            </SimpleGrid>
            {lines.length > 0 && (
                <Table.ScrollContainer minWidth={600}>
                    <Table>
                        <Table.Thead>
                            <Table.Tr>
                                <Table.Th style={headerCellStyle}>Commodity</Table.Th>
                                <Table.Th style={headerCellStyle}>HS code</Table.Th>
                                <Table.Th style={headerCellStyle}>Made in</Table.Th>
                                <Table.Th style={headerCellStyle} ta="right">Qty</Table.Th>
                                <Table.Th style={headerCellStyle} ta="right">Pieces</Table.Th>
                                <Table.Th style={headerCellStyle} ta="right">Weight (kg)</Table.Th>
                                <Table.Th style={headerCellStyle} ta="right">Unit price</Table.Th>
                            </Table.Tr>
                        </Table.Thead>
                        <Table.Tbody>
                            {lines.map(line => (
                                <Table.Tr key={line.lineNumber}>
                                    <Table.Td style={cellStyle}>{line.description}</Table.Td>
                                    <Table.Td style={cellStyle}>{line.harmonizedCode || '—'}</Table.Td>
                                    <Table.Td style={cellStyle}>{line.countryOfManufacture}</Table.Td>
                                    <Table.Td style={cellStyle} ta="right">{line.quantity} {line.quantityUnits}</Table.Td>
                                    <Table.Td style={cellStyle} ta="right">{line.numberOfPieces}</Table.Td>
                                    <Table.Td style={cellStyle} ta="right">{line.weightKg}</Table.Td>
                                    <Table.Td style={cellStyle} ta="right">
                                        {line.unitPriceAmount.toFixed(2)} {line.currency}
                                    </Table.Td>
                                </Table.Tr>
                            ))}
                        </Table.Tbody>
                    </Table>
                </Table.ScrollContainer>
            )}
        </Paper>
    );
});
