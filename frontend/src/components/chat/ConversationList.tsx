import React, { useState, useEffect } from 'react';
import { Search, Plus, Menu, Users } from 'lucide-react';
import {
  getRooms,
  searchUsers,
} from '../../api/chat';
import type { RoomDto, UserSearchResultDto } from '../../types';
import { ConversationItem } from './ConversationItem';
import './ConversationList.css';

interface ConversationListProps {
  onSelect: (slug: string) => void;
  activeSlug: string | null;
}

export function ConversationList({ onSelect, activeSlug }: ConversationListProps) {
  const [rooms, setRooms] = useState<RoomDto[]>([]);
  const [memberQuery, setMemberQuery] = useState<string>('');
  const [memberResults, setMemberResults] = useState<UserSearchResultDto[]>([]);
  const [searchFocused, setSearchFocused] = useState<boolean>(false);

  useEffect(() => {
    fetchRooms();
  }, []);

  useEffect(() => {
    const q = memberQuery.trim();
    if (q.length < 2) { setMemberResults([]); return; }
    let active = true;
    searchUsers(q).then((res) => { if (active) setMemberResults(res.data); }).catch(() => undefined);
    return () => { active = false; };
  }, [memberQuery]);

  const fetchRooms = async () => {
    try {
      const res = await getRooms();
      setRooms(res.data);
    } catch (err) {
      console.log('couldnt fetch rooms', err);
    }
  };

  const directRooms = rooms.filter((r) => r.type === 'direct');
  const normalRooms = rooms.filter((r) => r.type !== 'direct');

  return (
    <div className="conversation-list">
      <div className="conversation-header">
        <div className="search-wrap">
          <Search size={16} className="search-icon" />
          <input
            type="text"
            value={memberQuery}
            onChange={(e) => setMemberQuery(e.target.value)}
            onFocus={() => setSearchFocused(true)}
            onBlur={() => setSearchFocused(false)}
            placeholder="Search conversations"
            autoFocus
          />
        </div>
        <button className="new-conversation-btn" title="New conversation">
          <Plus size={18} />
        </button>
        <button className="menu-btn" title="More">
          <Menu size={18} />
        </button>
      </div>

      {memberResults.length > 0 && searchFocused && (
        <div className="search-results">
          <div className="search-results-header">People</div>
          {memberResults.map((u) => (
            <button
              key={u.id}
              className="search-result-item"
              onClick={() => {
                setMemberQuery('');
                setMemberResults([]);
                onSelect(`/rooms/direct-${u.id}`);
              }}
            >
              <div className="search-result-avatar">
                <Users size={20} />
              </div>
              <div className="search-result-info">
                <span className="search-result-name">{u.username}</span>
                <span className="search-result-sub">@{u.username}</span>
              </div>
            </button>
          ))}
        </div>
      )}

      <div className="conversation-scroller">
        {directRooms.length > 0 && (
          <>
            <div className="section-label">Direct messages</div>
            {directRooms.map((room) => (
              <ConversationItem
                key={room.id}
                room={room}
                active={activeSlug === room.slug}
                unreadCount={0}
                muted={false}
              />
            ))}
          </>
        )}
        {normalRooms.length > 0 && (
          <>
            <div className="section-label">Rooms</div>
            {normalRooms.map((room) => (
              <ConversationItem
                key={room.id}
                room={room}
                active={activeSlug === room.slug}
                unreadCount={0}
                muted={false}
              />
            ))}
          </>
        )}
        {rooms.length === 0 && (
          <div className="empty-state">
            <div className="empty-icon">💬</div>
            <p className="empty-title">No conversations yet</p>
            <p className="empty-sub">Start a new conversation to get started.</p>
          </div>
        )}
      </div>
    </div>
  );
}
