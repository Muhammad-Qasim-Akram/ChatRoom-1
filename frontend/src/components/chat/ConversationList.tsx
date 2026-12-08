import React, { useState, useEffect, useRef } from 'react';
import { Search, Plus, Users } from 'lucide-react';
import {
  createRoom,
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
  const [creatingUserId, setCreatingUserId] = useState<number | null>(null);
  const [searchError, setSearchError] = useState<string>('');
  const searchInputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    fetchRooms();
  }, []);

  useEffect(() => {
    const q = memberQuery.trim();
    if (q.length < 2) { setMemberResults([]); return; }
    let active = true;
    searchUsers(q)
      .then((res) => {
        if (active) {
          setMemberResults(res.data);
          setSearchError('');
        }
      })
      .catch(() => {
        if (active) setSearchError('Could not search users. Check your connection and try again.');
      });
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

  const startDirectConversation = async (target: UserSearchResultDto) => {
    setCreatingUserId(target.id);
    setSearchError('');
    try {
      const response = await createRoom('', 'private', [target.username]);
      setRooms((current) => current.some((room) => room.id === response.data.id)
        ? current
        : [...current, response.data]);
      setMemberQuery('');
      setMemberResults([]);
      setSearchFocused(false);
      onSelect(`/rooms/${response.data.slug}`);
    } catch (error) {
      const data = (error as { response?: { data?: { error?: string; detail?: string } } }).response?.data;
      setSearchError(data?.error || data?.detail || 'Could not start this conversation.');
    } finally {
      setCreatingUserId(null);
    }
  };

  const directRooms = rooms.filter((r) => r.type === 'direct');
  const normalRooms = rooms.filter((r) => r.type !== 'direct');

  return (
    <div className="conversation-list">
      <div className="conversation-list-header">
        <div className="search-wrap">
          <Search size={16} className="search-icon" />
          <input
            ref={searchInputRef}
            type="text"
            value={memberQuery}
            onChange={(e) => {
              setMemberQuery(e.target.value);
              setSearchError('');
            }}
            onFocus={() => setSearchFocused(true)}
            onBlur={() => setSearchFocused(false)}
            placeholder="Search people"
          />
        </div>
        <button
          className="new-conversation-btn"
          title="New conversation"
          onClick={() => searchInputRef.current?.focus()}
        >
          <Plus size={18} />
        </button>
      </div>

      {searchError && <p className="search-error" role="alert">{searchError}</p>}

      {memberResults.length > 0 && searchFocused && (
        <div className="search-results">
          <div className="search-results-header">People</div>
          {memberResults.map((u) => (
            <button
              key={u.id}
              className="search-result-item"
              disabled={creatingUserId !== null}
              onMouseDown={(event) => event.preventDefault()}
              onClick={() => startDirectConversation(u)}
            >
              <div className="search-result-avatar">
                <Users size={20} />
              </div>
              <div className="search-result-info">
                <span className="search-result-name">{u.username}</span>
                <span className="search-result-sub">
                  {creatingUserId === u.id ? 'Starting conversation…' : `@${u.username}`}
                </span>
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
