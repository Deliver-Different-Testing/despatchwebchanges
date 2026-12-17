import React, {useState} from 'react';
import {Alert, Button, Drawer, Group, Loader, Tabs, Text} from '@mantine/core';
import {useQuoteDetail} from '../../hooks/useQuotesApi';
import {QUOTE_DRAWER_TABS, type QuoteDrawerTab} from './quoteDrawerTabs';
import {canAccept, canUnvoid, canVoid} from './quoteFormat';

export interface QuoteDrawerProps {
    jobId: number | null;
    onClose: () => void;
    onAccept: (jobId: number) => void;
    onVoid: (jobId: number) => void;
    onUnvoid: (jobId: number) => void;
    busy: boolean;
    tabs?: readonly QuoteDrawerTab[];
}

export const QuoteDrawer: React.FC<QuoteDrawerProps> = ({jobId, onClose, onAccept, onVoid, onUnvoid, busy, tabs = QUOTE_DRAWER_TABS}) => {
    const {data: detail, isLoading, isError} = useQuoteDetail(jobId);
    const [active, setActive] = useState<string>(tabs[0]?.id ?? 'details');
    const quote = detail?.quote;

    return (
        <Drawer opened={jobId != null} onClose={onClose} position="right" size="lg" title={quote ? `Quote ${quote.jobNumber}` : 'Quote'}>
            {isLoading && <Loader size="sm"/>}
            {isError && <Alert color="red">We couldn't open this quote.</Alert>}
            {detail && quote && (
                <>
                    <Group gap="xs" mb="md">
                        {canAccept(quote) && <Button size="xs" disabled={busy} onClick={() => onAccept(quote.jobId)}>Accept for the customer</Button>}
                        {canVoid(quote) && <Button size="xs" variant="default" disabled={busy} onClick={() => onVoid(quote.jobId)}>Void</Button>}
                        {canUnvoid(quote) && <Button size="xs" variant="default" disabled={busy} onClick={() => onUnvoid(quote.jobId)}>Un-void</Button>}
                    </Group>
                    <Tabs value={active} onChange={value => setActive(value ?? tabs[0]?.id ?? 'details')}>
                        <Tabs.List>
                            {tabs.map(tab => <Tabs.Tab key={tab.id} value={tab.id}>{tab.label}</Tabs.Tab>)}
                        </Tabs.List>
                        {tabs.map(tab => (
                            <Tabs.Panel key={tab.id} value={tab.id} pt="md">
                                <tab.render detail={detail}/>
                            </Tabs.Panel>
                        ))}
                    </Tabs>
                </>
            )}
            {!detail && !isLoading && !isError && <Text c="dimmed">Choose a quote.</Text>}
        </Drawer>
    );
};
