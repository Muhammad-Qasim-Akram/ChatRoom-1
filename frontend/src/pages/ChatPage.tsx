import React, { useState, useEffect } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { ConversationSidebar } from '../components/chat/ConversationSidebar';
import { ConversationView } from '../components/chat/ConversationView';
import './ChatPage.css';

export default function ChatPage() {
  const { slug } = useParams<{ slug: string }>();
  const navigate = useNavigate();

  const [activeSlug, setActiveSlug] = useState<string | null>(slug ?? null);

  useEffect(() => {
    if (slug) setActiveSlug(slug);
  }, [slug]);

  const handleSelect = (target: string) => {
    setActiveSlug(target);
    if (target === '/') {
      navigate('/rooms', { replace: true });
    } else {
      navigate(target, { replace: true });
    }
  };

  return (
    <div className={`chat-layout${activeSlug ? ' chat-layout-open' : ''}`}>
      <ConversationSidebar activeSlug={activeSlug} onSelect={handleSelect} />
      {activeSlug && activeSlug !== '/' && (
        <ConversationView
          key={activeSlug}
          slug={activeSlug.replace(/^\/rooms\//, '')}
        />
      )}
    </div>
  );
}
