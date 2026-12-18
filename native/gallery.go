package groupshare

import (
	"bytes"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"sync"
	"time"

	"github.com/yetone/magpie/internal/edit"
	"github.com/yetone/magpie/internal/settings"
)

// Store only public fields. Local ownership, likes and model matches are
// recomputed when reading, exactly as for a fresh gallery page.
type publicCard struct {
	ID          string
	Title       string
	Description string
	Members     []string
	Routing     string
	Uses        int
	Likes       int
	Version     int
}

type publicPage struct {
	At    int64
	Cards []publicCard
}

type CachedGallery struct {
	Gallery
	At          int64
	Unavailable bool
}

var galleryFiles sync.Mutex

func galleryFile(order string) string {
	site := sha256.Sum256([]byte(Site()))
	return filepath.Join(settings.Dir(), fmt.Sprintf("gallery-v1-%x-%s.json", site[:12], sortOf(order)))
}

func SavePublicPage(order string, g Gallery) int64 {
	galleryFiles.Lock()
	defer galleryFiles.Unlock()
	page := publicPage{At: time.Now().UnixMilli(), Cards: make([]publicCard, 0, len(g.Groups))}
	for _, c := range g.Groups {
		page.Cards = append(page.Cards, publicCard{c.ID, c.Title, c.Description, c.Members, c.Routing, c.Uses, c.Likes, c.Version})
	}
	path := galleryFile(order)
	data, err := json.Marshal(page)
	if err != nil || len(data) > 4<<20 || edit.WriteAtomic(path, data) != nil {
		return 0
	}
	saved, err := os.ReadFile(path)
	if err != nil || !bytes.Equal(saved, data) {
		return 0
	}
	return page.At
}

func ReadPublicPage(order string) CachedGallery {
	galleryFiles.Lock()
	defer galleryFiles.Unlock()
	path := galleryFile(order)
	info, err := os.Lstat(path)
	if os.IsNotExist(err) {
		return CachedGallery{}
	}
	bad := CachedGallery{Unavailable: true}
	if err != nil || !info.Mode().IsRegular() || info.Size() > 4<<20 {
		return bad
	}
	data, err := os.ReadFile(path)
	var page publicPage
	if err != nil || json.Unmarshal(data, &page) != nil || page.Cards == nil || page.At <= 0 || page.At > time.Now().UnixMilli() {
		return bad
	}
	g := Gallery{Groups: []Card{}}
	for _, c := range page.Cards {
		if c.ID == "" || c.Title == "" {
			return bad
		}
		g.Groups = append(g.Groups, Card{ID: c.ID, Title: c.Title, Description: c.Description, Members: c.Members, Routing: c.Routing, Uses: c.Uses, Likes: c.Likes, Version: c.Version})
	}
	return CachedGallery{Gallery: localGallery(g), At: page.At}
}

func ClearPublicPage(order string) bool {
	galleryFiles.Lock()
	defer galleryFiles.Unlock()
	path := galleryFile(order)
	if err := os.Remove(path); err != nil && !os.IsNotExist(err) {
		return false
	}
	_, err := os.Lstat(path)
	return os.IsNotExist(err)
}
